using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Sensors;
using Unity.MLAgents.Actuators;
using UnityEngine.InputSystem;
using System.Collections.Generic;
using Unity.VisualScripting;

public class ChickAgent : Agent
{
    public static List<ChickAgent> ActiveChicks = new List<ChickAgent>();
    public static ChickAgent CurrentlyViewedChick { get; set; } // Set by CameraController when chick cam is active

    [Header("Behavior Settings")]
    public float baseMoveSpeed = 5f;

    [Header("Distance Scaling")]
    [Tooltip("Range used to normalize distance observations. Set this near the max expected world-space distance.")]
    public float observationDistanceRange = 300f;
    [Tooltip("Range used for mother-attraction reward gradient. Proximity reward is zero at this distance and negative beyond ~15% of it.")]
    public float rewardAttractionRange = 80f;
    [Tooltip("Base per-step scale for mother proximity reward.")]
    public float proximityRewardScale = 0.02f;
    [Tooltip("Higher values make reward fall off faster as distance increases.")]
    public float proximityFalloffPower = 4f;

    [Header("Reward Weights")]
    [Tooltip("Base reward for collecting food.")]
    public float foodRewardBase = 0.6f;
    [Tooltip("Per-step shaping scale for approaching food — helps chicks learn to pursue food.")]
    public float foodApproachRewardScale = 1.0f;

    [Header("References")]
    public MotherHen motherHen;
    public PredatorController predator;
    public EvolutionManager evolutionManager;

    private Rigidbody rb;
    private float prevFoodDist;      // tracks nearest-food distance for shaping reward

    // Cached curriculum variables
    private float curHenProximityReward;
    private float curAlarmPenalty;

    // Cached observation values — written in CollectObservations, read by OnGUI
    private float   _obsMotherDistRaw;
    private float   _obsPredatorDist;
    private float   _obsAlarmActive;
    private float   _obsChickDist;
    private float   _obsFoodDist;
    private float   _obsWarmth;
    private float   _obsAlignment;
    private float   _obsAge;
    private bool    _debugInWarmthZone;
    private float   _debugWarmthRewardThisStep;
    private float   _debugProximityRewardThisStep;
    private float   _debugFoodRewardThisStep;
    private float   _debugFoodApproachThisStep;
    private float   _debugAlarmRewardTotal;
    
    // Fitness tracking — working values reset each episode
    public bool survived { get; private set; }
    public int foodCollected { get; private set; }
    public int timeNearMother { get; private set; } // Ticks
    public int timeAloneInAlarm { get; private set; } // Ticks

    // Snapshot saved in FinishEpisode() before EndEpisode() resets working values.
    // CalculateFitness reads these — they are never reset by OnEpisodeBegin.
    public float storedCumulativeReward;
    public bool storedSurvived { get; private set; }
    public int storedFoodCollected { get; private set; }
    public int storedTimeNearMother { get; private set; }
    public int storedTimeAloneInAlarm { get; private set; }

    // Expose snapshot of last-observed distances for generation-level logging
    public float storedMotherDist { get; private set; }
    public float storedPredatorDist { get; private set; }

    public override void Initialize()
    {
        rb = GetComponent<Rigidbody>();
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        if (!ActiveChicks.Contains(this)) ActiveChicks.Add(this);
    }

    protected override void OnDisable()
    {
        base.OnDisable();
        if (ActiveChicks.Contains(this)) ActiveChicks.Remove(this);
    }

    public override void OnEpisodeBegin()
    {
        EnsureRuntimeReferences();

        // Curriculum training parameter pulls
        foodApproachRewardScale = Academy.Instance.EnvironmentParameters.GetWithDefault("food_approach_scale", 1.0f);
        foodRewardBase = Academy.Instance.EnvironmentParameters.GetWithDefault("food_reward_base", 0.6f);
        curHenProximityReward = Academy.Instance.EnvironmentParameters.GetWithDefault("hen_proximity_reward", 0.004f);
        curAlarmPenalty = Academy.Instance.EnvironmentParameters.GetWithDefault("alarm_penalty", -0.0075f);

        survived = false; // Will be set true if survives
        foodCollected = 0;
        timeNearMother = 0;
        timeAloneInAlarm = 0;

        // Initialize nearest-food distance tracker so per-step shaping has a stable baseline.
        prevFoodDist = observationDistanceRange;

    
        // storedCumulativeReward and storedX fields are intentionally NOT reset here;
        // they are snapshots written in FinishEpisode() and read by CalculateFitness().
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        _debugInWarmthZone = false;
        _debugWarmthRewardThisStep = 0f;
        _debugProximityRewardThisStep = 0f;
        _debugFoodRewardThisStep = 0f;
        _debugFoodApproachThisStep = 0f;
        _debugAlarmRewardTotal = 0f;
    }

    void EnsureRuntimeReferences()
    {
        if (motherHen == null && evolutionManager != null && evolutionManager.motherHen != null)
            motherHen = evolutionManager.motherHen;

        if (predator == null && evolutionManager != null && evolutionManager.predator != null)
            predator = evolutionManager.predator;

        if (motherHen == null)
            motherHen = FindAnyObjectByType<MotherHen>();

        if (predator == null)
            predator = FindAnyObjectByType<PredatorController>(FindObjectsInactive.Include);
    }

    bool TryGetPredatorPosition(out Vector3 predatorPosition)
    {
        EnsureRuntimeReferences();

        if (predator != null)
        {
            predatorPosition = predator.GetCurrentPosition();
            return true;
        }

        PredatorController foundPredator = FindAnyObjectByType<PredatorController>(FindObjectsInactive.Include);
        if (foundPredator != null)
        {
            predator = foundPredator;
            predatorPosition = foundPredator.GetCurrentPosition();
            return true;
        }

        predatorPosition = default;
        return false;
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        EnsureRuntimeReferences();
        float obsRange = Mathf.Max(1f, observationDistanceRange);

        if (motherHen == null)
        {
            // Keep observation size stable when references are missing.
            sensor.AddObservation(Vector2.zero); // Mother dir
            sensor.AddObservation(obsRange);     // Mother dist (raw)
            sensor.AddObservation(obsRange);     // Predator dist (raw default far)
            sensor.AddObservation(0f);           // Alarm active
            sensor.AddObservation(Vector2.zero); // Nearest chick dir
            sensor.AddObservation(1f);           // Nearest chick dist
            sensor.AddObservation(Vector2.zero); // Nearest food dir
            sensor.AddObservation(1f);           // Nearest food dist
            sensor.AddObservation(Vector2.zero); // Velocity dir
            sensor.AddObservation(0f);           // Alignment
            sensor.AddObservation(MaxStep > 0 ? (float)StepCount / MaxStep : 0f); // Age

            _obsMotherDistRaw = obsRange;
            _obsPredatorDist = obsRange;
            _obsAlarmActive = 0f;
            _obsChickDist = 1f;
            _obsFoodDist = 1f;
            _obsWarmth = 0f;
            _obsAlignment = 0f;
            _obsAge = MaxStep > 0 ? (float)StepCount / MaxStep : 0f;
            return;
        }

        // 1. Mother Direction (2) & Distance (1)
        Vector3 motherPos = motherHen.GetWarmthCenterPosition();
        Vector3 toMother = motherPos - transform.position;
        Vector2 toMotherPlanar = new Vector2(toMother.x, toMother.z);
        _obsMotherDistRaw = toMotherPlanar.magnitude;
        Vector2 motherDir = _obsMotherDistRaw > 0.0001f ? (toMotherPlanar / _obsMotherDistRaw) : Vector2.zero;
        // Add raw distance instead of a normalized distance — easier to interpret
        // during debugging and visualization.
        sensor.AddObservation(motherDir);
        sensor.AddObservation(_obsMotherDistRaw);

        // 2. Predator (distance only)
        // Use the predator reference if available
        if (TryGetPredatorPosition(out Vector3 predatorPos))
        {
            Vector3 toPredator = predatorPos - transform.position;
            Vector3 toPredatorFlat3 = new Vector3(toPredator.x, 0f, toPredator.z);
            float dist = toPredatorFlat3.magnitude;
            // Store raw distance (world units) for consistency with mother distance.
            _obsPredatorDist = dist;
        }
        else
        {
            _obsPredatorDist = obsRange;
        }
        sensor.AddObservation(_obsPredatorDist);

        // 3. Alarm Active (1)
        _obsAlarmActive = motherHen.isAlarmActive ? 1f : 0f;
        sensor.AddObservation(_obsAlarmActive);

        // 4. Nearest Chick (2+1)
        ChickAgent nearestChick = GetNearestSibling();
        if (nearestChick != null)
        {
            Vector3 toChick = nearestChick.transform.position - transform.position;
            Vector2 toChickPlanar = new Vector2(toChick.x, toChick.z);
            float toChickDist = toChickPlanar.magnitude;
            Vector2 chickDir = toChickDist > 0.0001f ? (toChickPlanar / toChickDist) : Vector2.zero;
            _obsChickDist = toChickDist / obsRange;
            sensor.AddObservation(chickDir);
        }
        else
        {
            _obsChickDist = 1f;
            sensor.AddObservation(Vector2.zero);
        }
        sensor.AddObservation(_obsChickDist);

        // 5. Nearest Food (2+1)
        Food nearestFood = GetNearestFood();
        if (nearestFood != null)
        {
            Vector3 toFood = nearestFood.transform.position - transform.position;
            Vector2 toFoodPlanar = new Vector2(toFood.x, toFood.z);
            float toFoodDist = toFoodPlanar.magnitude;
            Vector2 foodDir = toFoodDist > 0.0001f ? (toFoodPlanar / toFoodDist) : Vector2.zero;
            _obsFoodDist = toFoodDist / obsRange;
            sensor.AddObservation(foodDir);
        }
        else
        {
            _obsFoodDist = 1f;
            sensor.AddObservation(Vector2.zero);
        }
        sensor.AddObservation(_obsFoodDist);

        // 6. Warmth Proximity (computed for debug; not observed)
        _obsWarmth = Mathf.Clamp01(1f - (_obsMotherDistRaw / obsRange));

        // 7. Velocity (2)
        Vector2 planarVelocity = new Vector2(rb.linearVelocity.x, rb.linearVelocity.z);
        Vector2 velocityDir = planarVelocity.sqrMagnitude > 0.0001f ? planarVelocity.normalized : Vector2.zero;
        sensor.AddObservation(velocityDir);

        // 8. Scalar alignment to mother [-1, 1]: +1 moving directly toward, -1 away.
        _obsAlignment = Vector2.Dot(velocityDir, motherDir);
        sensor.AddObservation(_obsAlignment);

        // 9. Age (1) -> StepCount normalized (safe against MaxStep=0)
        _obsAge = MaxStep > 0 ? (float)StepCount / MaxStep : 0f;
        sensor.AddObservation(_obsAge);
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        EnsureRuntimeReferences();

        // Movement
        float moveX = actions.ContinuousActions[0];
        float moveZ = actions.ContinuousActions[1];

        Vector3 move = new Vector3(moveX, 0, moveZ);
        if (move.magnitude > 1f) move.Normalize();
        float speed = baseMoveSpeed;

        // Use velocity instead of MovePosition — more reliable with physics
        rb.linearVelocity = new Vector3(move.x * speed, rb.linearVelocity.y, move.z * speed);

        if (move.sqrMagnitude > 0.01f)
        {
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(move), 0.15f);
        }

        if (motherHen == null)
        {
            _debugInWarmthZone = false;
            _debugWarmthRewardThisStep = 0f;
            _debugProximityRewardThisStep = 0f;
            _debugFoodApproachThisStep = 0f;
            return;
        }

        // Rewards logic per step

        Vector3 motherPos = motherHen.GetWarmthCenterPosition();
        Vector2 toMotherPlanar = new Vector2(motherPos.x - transform.position.x, motherPos.z - transform.position.z);
        float distToMother = toMotherPlanar.magnitude;
        _debugInWarmthZone = distToMother < motherHen.warmthRadius;
        _debugWarmthRewardThisStep = 0f;
        _debugProximityRewardThisStep = 0f;

        // ===== OLD REWARD SCHEME (COMMENTED OUT FOR TESTING NEW SCHEME) =====
        /*
        // Small gradient reward anchored to the warmth radius so moving toward
        // the hen is always slightly better than drifting away.
        float attractionRange = Mathf.Max(motherHen.warmthRadius + 0.001f, rewardAttractionRange);
        float outsideRange = Mathf.Max(0.001f, attractionRange - motherHen.warmthRadius);
        float boundaryDistance = Mathf.Max(0f, distToMother - motherHen.warmthRadius);
        float proximity01 = Mathf.Clamp01(1f - (boundaryDistance / outsideRange));
        float shapedProximity = Mathf.Pow(proximity01, Mathf.Max(1f, proximityFalloffPower));
        float proximitySignal = (shapedProximity * 2f) - 1f;
        float proximityReward = proximitySignal * proximityRewardScale;
        // Only award the proximity gradient when the chick is outside the warmth zone.
        if (!_debugInWarmthZone)
        {
            AddReward(proximityReward);
            _debugProximityRewardThisStep = proximityReward;
        }
        else
        {
            _debugProximityRewardThisStep = 0f;
        }
        */
        // ===== END OLD REWARD SCHEME =====

        if (_debugInWarmthZone) timeNearMother++;

        // ===== OLD REWARD SCHEME (COMMENTED OUT FOR TESTING NEW SCHEME) =====
        /*
        // Zone bonus — being inside warmth is the primary desirable state.
        if (_debugInWarmthZone)
        {
            float warmthZoneReward = 0.001f;
            AddReward(warmthZoneReward);
            _debugWarmthRewardThisStep = warmthZoneReward;
        }
        */
        // ===== END OLD REWARD SCHEME =====

        // ===== NEW REWARD SCHEME =====
        // Reward for being within 75 units of the hen
        float henProximityThreshold = 75f;
        if (distToMother <= henProximityThreshold)
        {
            float henReward = curHenProximityReward;
            AddReward(henReward);
            _debugProximityRewardThisStep = henReward;
        }
        // ===== END NEW REWARD SCHEME =====

        // Alarm penalty: chick gets penalized when alarm is going off and NOT in warmth radius
        if (motherHen.isAlarmActive && distToMother > motherHen.warmthRadius)
        {
            float penalty = curAlarmPenalty;
            AddReward(penalty);
            _debugAlarmRewardTotal += penalty;
            timeAloneInAlarm++;
        }

        // Small per-step shaping reward for approaching the nearest food item.
        // This encourages pursuit of food even when a direct collection reward is sparse.
        Food nearestFood = GetNearestFood();
        if (nearestFood != null)
        {
            Vector3 toFood = nearestFood.transform.position - transform.position;
            Vector2 toFoodPlanar = new Vector2(toFood.x, toFood.z);
            float currentFoodDist = toFoodPlanar.magnitude;

            float approachDelta = prevFoodDist - currentFoodDist;
            if (approachDelta > 0f)
            {
                float approach01 = Mathf.Clamp01(approachDelta / Mathf.Max(1f, observationDistanceRange));
                float approachReward = approach01 * foodRewardBase * foodApproachRewardScale;
                AddReward(approachReward);
                _debugFoodApproachThisStep = approachReward;
                _debugFoodRewardThisStep += approachReward;
            }

            prevFoodDist = currentFoodDist;
        }
        else
        {
            prevFoodDist = observationDistanceRange;
        }

        // Check Max Step for survival (MaxStep==0 means no timeout, skip)
        if (MaxStep > 0 && StepCount >= MaxStep - 1)
        {
            survived = true;
            // Scale with episode length so the bonus stays meaningful regardless of MaxStep
            float survivalReward = 0.1f * MaxStep / 1000f;
            AddReward(survivalReward);
            FinishEpisode();
        }
    }

    // Reward for collecting food
    void OnTriggerEnter(Collider other)
    {
        if (other.CompareTag("Food"))
        {
            Food f = other.GetComponent<Food>();
            if (f)
            {
                f.Collect();
                foodCollected++;

                // Give a flat reward for collecting food
                float foodReward = foodRewardBase;
                AddReward(foodReward);
                _debugFoodRewardThisStep += foodReward;
            }
        }
    }

    // Penalty for being caught by predator
    public void WasCaught()
    {
        survived = false;
        float caughtPenalty = -1f;
        AddReward(caughtPenalty);
        FinishEpisode();
    }

    void FinishEpisode()
    {
        // Snapshot everything BEFORE EndEpisode(), which calls OnEpisodeBegin()
        // synchronously and would reset the working variables to zero.
        storedCumulativeReward = GetCumulativeReward();
        storedSurvived = survived;
        storedFoodCollected = foodCollected;
        storedTimeNearMother = timeNearMother;
        storedTimeAloneInAlarm = timeAloneInAlarm;

        // Snapshot last-observed distances (world units). These are useful
        // for generation-level stats and debugging.
        storedMotherDist = _obsMotherDistRaw;
        storedPredatorDist = _obsPredatorDist;

        if (evolutionManager) evolutionManager.RecordFitness(this);
        EndEpisode();
        gameObject.SetActive(false); // Wait for next generation
    }



    void OnGUI()
    {
        // Only show GUI if this chick is the currently viewed one in the camera
        if (CurrentlyViewedChick != this) return;

        const float x = 10f, pw = 245f, lh = 17f;
        const int rowCount = 17;
        float y = 10f;

        var style = new GUIStyle(GUI.skin.label) { richText = true, fontSize = 11 };

        string Hex(float t)
        {
            Color c = Color.Lerp(Color.red, Color.green, Mathf.Clamp01(t));
            return "#" + UnityEngine.ColorUtility.ToHtmlStringRGB(c);
        }

        void Row(string label, float value, float goodT)
        {
            GUI.Label(new Rect(x, y, pw, lh), $"{label}: <color={Hex(goodT)}>{value:F5}</color>", style);
            y += lh;
        }

        GUI.Box(new Rect(x - 4f, 6f, pw + 8f, rowCount * lh + 8f), GUIContent.none);
        GUI.Label(new Rect(x, y, pw, lh), $"<b>{gameObject.name} — Network Observations</b>", style);
        y += lh;

        // Warmth
        // Show raw mother distance (world units) — compute fresh every frame for real-time display
        float motherDistDisplay = observationDistanceRange;
        Vector3 motherPos = motherHen.GetWarmthCenterPosition();
        Vector2 toMotherPlanar = new Vector2(motherPos.x - transform.position.x, motherPos.z - transform.position.z);
        motherDistDisplay = toMotherPlanar.magnitude;
        Row("Mother Dist",        motherDistDisplay,  1f - Mathf.Clamp01(motherDistDisplay / Mathf.Max(1f, observationDistanceRange)));
        Row("Warmth Radius",      motherHen != null ? motherHen.warmthRadius : 0f, motherHen != null ? 1f : 0f);
        Row("In Warmth Zone",     _debugInWarmthZone ? 1f : 0f, _debugInWarmthZone ? 1f : 0f);
        Row("Warmth Rwd / Step",  _debugWarmthRewardThisStep, _debugWarmthRewardThisStep > 0f ? 1f : 0f);
        Row("Gradient Rwd",      _debugProximityRewardThisStep, (_debugProximityRewardThisStep + proximityRewardScale) / (2f * proximityRewardScale));
        Row("Alarm Rwd Cumulative", _debugAlarmRewardTotal, _debugAlarmRewardTotal >= 0f ? 1f : 0f);
        Row("Food Approach Rwd",     _debugFoodApproachThisStep, _debugFoodApproachThisStep > 0f ? 1f : 0f);
        Row("Food Rwd Cumulative",    _debugFoodRewardThisStep, _debugFoodRewardThisStep > 0f ? 1f : 0f);
        Row("Cumulative Reward",  GetCumulativeReward(), GetCumulativeReward() >= 0f ? 1f : 0f);
        // Predator
        // Compute distance fresh every frame for real-time display
        float predatorDistDisplay = observationDistanceRange;
        if (TryGetPredatorPosition(out Vector3 predatorPos))
        {
            Vector3 toPredator = predatorPos - transform.position;
            Vector3 toPredatorFlat = new Vector3(toPredator.x, 0f, toPredator.z);
            predatorDistDisplay = toPredatorFlat.magnitude;
        }
        float predatorGoodT = Mathf.Clamp01(predatorDistDisplay / Mathf.Max(1f, observationDistanceRange));
        Row("Predator Dist",      predatorDistDisplay,   predatorGoodT);
        // Alarm
        Row("Alarm Active",       _obsAlarmActive,    1f - _obsAlarmActive);
        // Chick
        Row("Chick Dist",         _obsChickDist,      1f - _obsChickDist);
        // Food
        Row("Food Dist",          _obsFoodDist,       1f - _obsFoodDist);
        // Scalars
        Row("Warmth Proximity",   _obsWarmth,         _obsWarmth);
        Row("Age (norm)",         _obsAge,            1f - _obsAge);
    }

    ChickAgent GetNearestSibling()
    {
        float minDist = float.MaxValue;
        ChickAgent nearest = null;
        if (ActiveChicks != null)
        {
            foreach (var chick in ActiveChicks)
            {
                if (chick == this) continue;
                if (chick == null || !chick.gameObject.activeInHierarchy) continue;
                
                float d = Vector3.Distance(transform.position, chick.transform.position);
                if (d < minDist)
                {
                    minDist = d;
                    nearest = chick;
                }
            }
        }
        return nearest;
    }

    Food GetNearestFood()
    {
        float minDist = float.MaxValue;
        Food nearest = null;
        if (Food.ActiveFoods != null)
        {
            foreach (var f in Food.ActiveFoods)
            {
                if (f == null) continue;
                float d = Vector3.Distance(transform.position, f.transform.position);
                if (d < minDist)
                {
                    minDist = d;
                    nearest = f;
                }
            }
        }
        return nearest;
    }

    // Heuristic for manual testing — uses New Input System
    // W/S moves forward/back relative to chick facing; A/D rotates left/right.
    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var ca = actionsOut.ContinuousActions;
        var kb = Keyboard.current;
        if (kb == null) return;

        // Rotation: A/D turn the chick in place
        float turn = 0f;
        if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) turn += 1f;
        if (kb.aKey.isPressed || kb.leftArrowKey.isPressed)  turn -= 1f;
        transform.Rotate(0f, turn * 120f * Time.deltaTime, 0f);

        // Forward/back movement along the chick's local forward axis
        float throttle = 0f;
        if (kb.wKey.isPressed || kb.upArrowKey.isPressed)   throttle += 1f;
        if (kb.sKey.isPressed || kb.downArrowKey.isPressed) throttle -= 1f;

        Vector3 move = transform.forward * throttle;
        ca[0] = move.x; 
        ca[1] = move.z;
    }
}