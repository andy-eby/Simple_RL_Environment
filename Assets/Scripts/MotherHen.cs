using UnityEngine;
using UnityEngine.AI;

[RequireComponent(typeof(NavMeshAgent))]
public class MotherHen : MonoBehaviour
{
    [Header("Patrol Settings")]
    public Transform[] waypoints;
    public float patrolSpeed = 2.5f;

    [Header("Alarm Logic")]
    public Transform predator; // Assigned by EvolutionManager or Inspector
    public float alarmTriggerDistance = 50f;
    public bool isAlarmActive = false;

    [Header("Warmth Zone")]
    public float warmthRadius = 4f;
    [Tooltip("Optional explicit center for warmth/reward distance checks. If not assigned, uses this object's transform.")]
    public Transform warmthCenter;

    [Header("Runtime Visualization")]
    [Tooltip("Draws the warmth radius as a ring during play mode, including in builds.")]
    public bool showWarmthRadiusInGame = true;
    public Color warmthRadiusColor = new Color(1f, 0.85f, 0.1f, 0.95f);
    [Range(16, 128)] public int warmthRingSegments = 64;
    public float warmthRingLineWidth = 0.05f;
    public float warmthRingHeightOffset = 0.03f;
    [Tooltip("Draws concentric rings showing the hen-attraction reward gradient during play mode.")]
    public bool showRewardGradientInGame = true;
    [Tooltip("Optional override for the outer gradient radius. If <= warmthRadius, the first active chick's rewardAttractionRange is used.")]
    public float rewardGradientRangeOverride = -1f;
    [Range(2, 8)] public int rewardGradientBands = 4;
    public Color rewardGradientInnerColor = new Color(0.25f, 1f, 0.35f, 0.6f);
    public Color rewardGradientOuterColor = new Color(1f, 0.35f, 0.2f, 0.2f);
    [Tooltip("Draws the alarm trigger radius as a ring during play mode, including in builds.")]
    public bool showAlarmRadiusInGame = true;
    public Color alarmRadiusColor = new Color(1f, 0.15f, 0.15f, 0.9f);
    [Range(16, 128)] public int alarmRingSegments = 64;
    public float alarmRingLineWidth = 0.05f;
    public float alarmRingHeightOffset = 0.02f;

    [Header("Visual/Audio")]
    public AudioSource audioSource;
    public AudioClip cluckSound;
    public AudioClip alarmSound;

    private NavMeshAgent agent;
    private int currentWaypointIndex = 0;
    private LineRenderer warmthRingRenderer;
    private LineRenderer alarmRingRenderer;
    private LineRenderer[] rewardGradientRenderers;

    void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        agent.speed = patrolSpeed;
        EnsureWarmthRingRenderer();
        EnsureAlarmRingRenderer();
        EnsureRewardGradientRenderers();
    }

    void Start()
    {
        if (waypoints.Length > 0)
        {
            SetNextWaypoint();
        }
        
        // Start with clucking audio by default
        if (audioSource && cluckSound)
        {
            audioSource.clip = cluckSound;
            audioSource.loop = true;
            audioSource.Play();
        }
    }

    void Update()
    {
        PatrolBehavior();
        CheckPredator();
        UpdateWarmthRing();
        UpdateAlarmRing();
        UpdateRewardGradientRings();
    }

    void EnsureWarmthRingRenderer()
    {
        if (warmthRingRenderer != null) return;

        GameObject ringObject = new GameObject("WarmthRadiusRing");
        ringObject.transform.SetParent(transform, false);

        warmthRingRenderer = ringObject.AddComponent<LineRenderer>();
        warmthRingRenderer.useWorldSpace = true;
        warmthRingRenderer.loop = true;
        warmthRingRenderer.numCapVertices = 2;
        warmthRingRenderer.numCornerVertices = 2;
        warmthRingRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        warmthRingRenderer.receiveShadows = false;

        // Built-in material to avoid extra asset setup.
        warmthRingRenderer.material = new Material(Shader.Find("Sprites/Default"));
    }

    void EnsureAlarmRingRenderer()
    {
        if (alarmRingRenderer != null) return;

        GameObject ringObject = new GameObject("AlarmRadiusRing");
        ringObject.transform.SetParent(transform, false);

        alarmRingRenderer = ringObject.AddComponent<LineRenderer>();
        alarmRingRenderer.useWorldSpace = true;
        alarmRingRenderer.loop = true;
        alarmRingRenderer.numCapVertices = 2;
        alarmRingRenderer.numCornerVertices = 2;
        alarmRingRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        alarmRingRenderer.receiveShadows = false;

        // Built-in material to avoid extra asset setup.
        alarmRingRenderer.material = new Material(Shader.Find("Sprites/Default"));
    }

    void EnsureRewardGradientRenderers()
    {
        int bandCount = Mathf.Max(2, rewardGradientBands);
        if (rewardGradientRenderers != null && rewardGradientRenderers.Length == bandCount)
        {
            bool allValid = true;
            for (int i = 0; i < rewardGradientRenderers.Length; i++)
            {
                if (rewardGradientRenderers[i] == null)
                {
                    allValid = false;
                    break;
                }
            }
            if (allValid) return;
        }

        rewardGradientRenderers = new LineRenderer[bandCount];
        for (int i = 0; i < bandCount; i++)
        {
            GameObject ringObject = new GameObject($"RewardGradientRing_{i}");
            ringObject.transform.SetParent(transform, false);

            LineRenderer renderer = ringObject.AddComponent<LineRenderer>();
            renderer.useWorldSpace = true;
            renderer.loop = true;
            renderer.numCapVertices = 2;
            renderer.numCornerVertices = 2;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.material = new Material(Shader.Find("Sprites/Default"));
            rewardGradientRenderers[i] = renderer;
        }
    }

    float GetRewardGradientOuterRadius()
    {
        if (rewardGradientRangeOverride > warmthRadius)
        {
            return rewardGradientRangeOverride;
        }

        if (ChickAgent.ActiveChicks != null)
        {
            for (int i = 0; i < ChickAgent.ActiveChicks.Count; i++)
            {
                ChickAgent chick = ChickAgent.ActiveChicks[i];
                if (chick == null) continue;
                return Mathf.Max(warmthRadius, chick.rewardAttractionRange);
            }
        }

        return warmthRadius;
    }

    void UpdateWarmthRing()
    {
        if (warmthRingRenderer == null)
        {
            EnsureWarmthRingRenderer();
        }

        if (warmthRingRenderer == null) return;

        bool shouldShow = showWarmthRadiusInGame && Application.isPlaying;
        warmthRingRenderer.enabled = shouldShow;
        if (!shouldShow) return;

        int segments = Mathf.Max(16, warmthRingSegments);
        warmthRingRenderer.positionCount = segments;
        warmthRingRenderer.startWidth = warmthRingLineWidth;
        warmthRingRenderer.endWidth = warmthRingLineWidth;
        warmthRingRenderer.startColor = warmthRadiusColor;
        warmthRingRenderer.endColor = warmthRadiusColor;

        Vector3 center = GetWarmthCenterPosition();
        center.y += warmthRingHeightOffset;

        float step = (Mathf.PI * 2f) / segments;
        for (int i = 0; i < segments; i++)
        {
            float angle = i * step;
            float x = Mathf.Cos(angle) * warmthRadius;
            float z = Mathf.Sin(angle) * warmthRadius;
            warmthRingRenderer.SetPosition(i, new Vector3(center.x + x, center.y, center.z + z));
        }
    }

    void UpdateAlarmRing()
    {
        if (alarmRingRenderer == null)
        {
            EnsureAlarmRingRenderer();
        }

        if (alarmRingRenderer == null) return;

        bool shouldShow = showAlarmRadiusInGame && Application.isPlaying;
        alarmRingRenderer.enabled = shouldShow;
        if (!shouldShow) return;

        int segments = Mathf.Max(16, alarmRingSegments);
        alarmRingRenderer.positionCount = segments;
        alarmRingRenderer.startWidth = alarmRingLineWidth;
        alarmRingRenderer.endWidth = alarmRingLineWidth;
        alarmRingRenderer.startColor = alarmRadiusColor;
        alarmRingRenderer.endColor = alarmRadiusColor;

        Vector3 center = transform.position;
        center.y += alarmRingHeightOffset;

        float step = (Mathf.PI * 2f) / segments;
        for (int i = 0; i < segments; i++)
        {
            float angle = i * step;
            float x = Mathf.Cos(angle) * alarmTriggerDistance;
            float z = Mathf.Sin(angle) * alarmTriggerDistance;
            alarmRingRenderer.SetPosition(i, new Vector3(center.x + x, center.y, center.z + z));
        }
    }

    void UpdateRewardGradientRings()
    {
        EnsureRewardGradientRenderers();
        if (rewardGradientRenderers == null) return;

        bool shouldShow = showRewardGradientInGame && Application.isPlaying;
        float outerRadius = GetRewardGradientOuterRadius();
        if (outerRadius <= warmthRadius + 0.001f)
        {
            shouldShow = false;
        }

        for (int i = 0; i < rewardGradientRenderers.Length; i++)
        {
            if (rewardGradientRenderers[i] != null)
            {
                rewardGradientRenderers[i].enabled = shouldShow;
            }
        }

        if (!shouldShow) return;

        int segments = Mathf.Max(16, warmthRingSegments);
        Vector3 center = GetWarmthCenterPosition();
        center.y += warmthRingHeightOffset * 0.5f;

        for (int band = 0; band < rewardGradientRenderers.Length; band++)
        {
            LineRenderer renderer = rewardGradientRenderers[band];
            if (renderer == null) continue;

            float t = rewardGradientRenderers.Length == 1 ? 1f : (float)(band + 1) / rewardGradientRenderers.Length;
            float radius = Mathf.Lerp(warmthRadius, outerRadius, t);
            Color color = Color.Lerp(rewardGradientInnerColor, rewardGradientOuterColor, t);

            renderer.positionCount = segments;
            renderer.startWidth = warmthRingLineWidth * 0.6f;
            renderer.endWidth = warmthRingLineWidth * 0.6f;
            renderer.startColor = color;
            renderer.endColor = color;

            float step = (Mathf.PI * 2f) / segments;
            for (int i = 0; i < segments; i++)
            {
                float angle = i * step;
                float x = Mathf.Cos(angle) * radius;
                float z = Mathf.Sin(angle) * radius;
                renderer.SetPosition(i, new Vector3(center.x + x, center.y, center.z + z));
            }
        }
    }

    void PatrolBehavior()
    {
        if (waypoints.Length == 0) return;

        if (!agent.pathPending && agent.remainingDistance < 0.5f)
        {
            SetNextWaypoint();
        }
    }

    void SetNextWaypoint()
    {
        if (waypoints.Length == 0) return;
        agent.destination = waypoints[currentWaypointIndex].position;
        currentWaypointIndex = (currentWaypointIndex + 1) % waypoints.Length;
    }

    /// <summary>
    /// Helper to set and ensure audio is playing with the given clip.
    /// </summary>
    void SetAudioClip(AudioClip clip)
    {
        if (!audioSource || !clip) return;
        
        // Only change the clip if it's different to avoid restart chops
        if (audioSource.clip != clip)
        {
            audioSource.clip = clip;
            audioSource.loop = true;
        }
        
        if (!audioSource.isPlaying)
        {
            audioSource.Play();
        }
    }

    void CheckPredator()
    {
        // Determine if alarm should be active
        bool shouldAlarm = false;
        if (predator != null && predator.gameObject.activeInHierarchy)
        {
            float dist = Vector3.Distance(transform.position, predator.position);
            shouldAlarm = dist < alarmTriggerDistance;
        }
        else
        {
            shouldAlarm = false;
        }
        
        // Update alarm state
        isAlarmActive = shouldAlarm;
        
        // Play the appropriate audio based on alarm state
        if (isAlarmActive)
        {
            SetAudioClip(alarmSound);
        }
        else
        {
            SetAudioClip(cluckSound);
        }
    }

    void OnDrawGizmos()
    {
        Vector3 center = GetWarmthCenterPosition();
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(center, warmthRadius);

        float outerGradientRadius = GetRewardGradientOuterRadius();
        if (outerGradientRadius > warmthRadius + 0.001f)
        {
            Gizmos.color = new Color(1f, 0.5f, 0.2f, 0.7f);
            Gizmos.DrawWireSphere(center, outerGradientRadius);
        }

        // Draw alarm trigger distance as a ring on the ground plane
        Gizmos.color = Color.red;
        DrawCircleGizmo(transform.position, alarmTriggerDistance, 32);
    }

    /// <summary>
    /// Helper to draw a circle ring gizmo on the ground plane (Y-up).
    /// </summary>
    void DrawCircleGizmo(Vector3 center, float radius, int segments = 32)
    {
        float angle = 0f;
        float step = (Mathf.PI * 2f) / segments;
        Vector3 lastPos = center + new Vector3(radius, 0f, 0f);

        for (int i = 0; i < segments; i++)
        {
            angle += step;
            float x = Mathf.Cos(angle) * radius;
            float z = Mathf.Sin(angle) * radius;
            Vector3 pos = new Vector3(center.x + x, center.y, center.z + z);
            Gizmos.DrawLine(lastPos, pos);
            lastPos = pos;
        }
    }

    public Vector3 GetWarmthCenterPosition()
    {
        return warmthCenter != null ? warmthCenter.position : transform.position;
    }
}
