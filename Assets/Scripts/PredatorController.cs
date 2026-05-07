using UnityEngine;
using UnityEngine.AI;

[RequireComponent(typeof(NavMeshAgent))]
public class PredatorController : MonoBehaviour
{
    [Header("References")]
    [Tooltip("Optional: assign the MotherHen so the predator avoids the warmth radius.")]
    public MotherHen motherHen;
    [Tooltip("Minimum distance to keep beyond the hen's warmth radius when avoiding (world units).")]
    public float warmthAvoidBuffer = 0.5f;
    public float catchRadius = 1.5f;
    [Tooltip("Distance from center to spawn. Keep inside the arena (arena half-extent is 15 for a 30x30 arena).")]
    public float spawnRadius = 13f;
    public float respawnDelay = 5f;
    [Tooltip("World-space center of the arena. Set this to match your ground plane's center.")]
    public Vector3 arenaCenter = Vector3.zero;
    [Header("Spawn Timing")]
    [Tooltip("If true, predator will spawn once at a random time during each episode instead of immediately on enable.")]
    public bool randomSpawnDuringEpisode = false;
    [Tooltip("Minimum seconds before predator first appears (only used when randomSpawnDuringEpisode=true).")]
    public float randomSpawnMin = 5f;
    [Tooltip("Maximum seconds before predator first appears (only used when randomSpawnDuringEpisode=true).")]
    public float randomSpawnMax = 60f;

    private NavMeshAgent agent;
    private ChickAgent targetChick;
    private bool isHunting = false;
    private Renderer[] cachedRenderers;
    private float baseSpeed = 3.5f;

    public Vector3 GetCurrentPosition()
    {
        if (agent != null && agent.isOnNavMesh)
            return agent.nextPosition;

        return transform.position;
    }

    void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        if (agent != null) baseSpeed = agent.speed;
        cachedRenderers = GetComponentsInChildren<Renderer>(true);
    }

    void Start()
    {
        // Delay by one frame so the NavMesh is guaranteed to be ready.
        // This fox is now managed only by spawn timing, not by a manual toggle.
        ScheduleRandomSpawn(forceActivate: true);
    }

    void OnEnable()
    {
        // Re-initialise hunting when the predator object is enabled.
        // CancelInvoke guards against a double-Respawn if this fires on first enable
        // before Start() has run (Start handles that case itself).
        if (agent != null)
        {
            CancelInvoke(nameof(Respawn));
            CancelInvoke(nameof(StartHunting));
            ScheduleRandomSpawn(forceActivate: true);
        }
    }

    /// <summary>
    /// Public API to schedule the predator to respawn.
    /// If <paramref name="forceActivate"/> is true and the predator GameObject
    /// is inactive, this will activate it so scheduling can occur (useful
    /// when a manager wants the predator present but hunting should start
    /// at a random time).
    /// </summary>
    public void ScheduleRandomSpawn(bool forceActivate = false)
    {
        if (forceActivate && !gameObject.activeInHierarchy)
            gameObject.SetActive(true);

        if (agent == null)
            agent = GetComponent<NavMeshAgent>();

        CancelInvoke(nameof(Respawn));
        CancelInvoke(nameof(StartHunting));

        if (randomSpawnDuringEpisode)
        {
            SetVisualsVisible(false);
            float t = Mathf.Max(0f, Random.Range(randomSpawnMin, randomSpawnMax));
            Invoke(nameof(Respawn), t);
        }
        else
        {
            SetVisualsVisible(true);
            Invoke(nameof(Respawn), 0.1f);
        }
    }

    void Update()
    {
        // Apply curriculum modifier for predator speed
        if (agent != null)
        {
            float speedMult = Unity.MLAgents.Academy.Instance.EnvironmentParameters.GetWithDefault("predator_speed_multiplier", 1.0f);
            agent.speed = baseSpeed * speedMult;
        }

        if (!isHunting) return;

        FindNearestChick();

        if (targetChick != null)
        {
            // If a MotherHen is assigned, don't allow the predator to path
            // into the hen's warmth radius — instead path to a point on the
            // perimeter so chicks inside remain safe.
            Vector3 desiredDest = targetChick.transform.position;
            if (motherHen != null)
            {
                Vector3 center = motherHen.GetWarmthCenterPosition();
                float warmth = motherHen.warmthRadius;
                float dToChickFromCenter = Vector3.Distance(center, desiredDest);

                if (dToChickFromCenter <= warmth + 0.01f)
                {
                    // Target is inside warmth — compute a point on the outer
                    // rim in the same direction and use that as destination.
                    Vector3 dir = (desiredDest - center);
                    dir.y = 0f;
                    if (dir.sqrMagnitude < 0.0001f)
                    {
                        // Chick is at center — pick an arbitrary rim point
                        dir = new Vector3(1f, 0f, 0f);
                    }
                    dir.Normalize();
                    Vector3 rimPos = center + new Vector3(dir.x, 0f, dir.z) * (warmth + 0.5f);
                    if (NavMesh.SamplePosition(rimPos, out NavMeshHit rimHit, 5f, NavMesh.AllAreas))
                    {
                        agent.SetDestination(rimHit.position);
                    }
                    else
                    {
                        agent.SetDestination(rimPos);
                    }
                }
                else
                {
                    agent.SetDestination(desiredDest);
                }
            }
            else
            {
                agent.SetDestination(desiredDest);
            }

            float dist = Vector3.Distance(transform.position, targetChick.transform.position);
            if (dist < catchRadius)
            {
                targetChick.WasCaught();
                Respawn();
            }

            // Runtime enforcement: if the predator somehow ends up inside the
            // hen's warmth radius (e.g. pathing corner cases or external warps),
            // push it back to the rim so chicks remain safe.
            if (motherHen != null)
            {
                Vector3 center = motherHen.GetWarmthCenterPosition();
                float warmth = motherHen.warmthRadius + Mathf.Max(0f, warmthAvoidBuffer);
                float dAgent = Vector3.Distance(transform.position, center);
                if (dAgent <= warmth)
                {
                    Vector3 outDir = (transform.position - center);
                    outDir.y = 0f;
                    if (outDir.sqrMagnitude < 0.0001f) outDir = new Vector3(1f, 0f, 0f);
                    outDir.Normalize();
                    Vector3 rim = center + new Vector3(outDir.x, 0f, outDir.z) * (motherHen.warmthRadius + warmthAvoidBuffer + 0.1f);
                    if (NavMesh.SamplePosition(rim, out NavMeshHit rimHit, 5f, NavMesh.AllAreas))
                    {
                        agent.Warp(rimHit.position);
                    }
                    else
                    {
                        agent.Warp(rim);
                    }
                    // Cancel current path so agent replans from the safe spot.
                    if (agent.isOnNavMesh) agent.ResetPath();
                }
            }
        }
    }

    void FindNearestChick()
    {
        float minDist = float.MaxValue;
        ChickAgent nearest = null;

        if (ChickAgent.ActiveChicks != null)
        {
            foreach (var chick in ChickAgent.ActiveChicks)
            {
                if (chick == null || !chick.gameObject.activeInHierarchy) continue;
                float d = Vector3.Distance(transform.position, chick.transform.position);
                if (d < minDist)
                {
                    minDist = d;
                    nearest = chick;
                }
            }
        }
        
        targetChick = nearest;
    }

    void Respawn()
    {
        isHunting = false;
        SetVisualsVisible(true);
        if (agent == null || !agent.enabled)
        {
            Debug.LogWarning("[Predator] Respawn skipped because the NavMeshAgent is not ready.");
            return;
        }

        if (agent.isOnNavMesh)
        {
            agent.ResetPath();
        }
        else
        {
            Debug.LogWarning("[Predator] Respawn skipped ResetPath because the agent is not on a NavMesh yet.");
        }
        CancelInvoke(nameof(StartHunting));

        // Raycast downward from high above to find the actual ground Y,
        // regardless of what arenaCenter.y is set to.
        float groundY = arenaCenter.y;
        Vector3 rayOrigin = new Vector3(arenaCenter.x, arenaCenter.y + 50f, arenaCenter.z);
        if (Physics.Raycast(rayOrigin, Vector3.down, out RaycastHit rayHit, 100f))
        {
            groundY = rayHit.point.y;
        }
        else
        {
            Debug.LogWarning($"[Predator] Raycast found no ground from {rayOrigin} — using arenaCenter.y={arenaCenter.y}");
        }

        Vector2 circle = Random.insideUnitCircle.normalized * spawnRadius;
        Vector3 desired = new Vector3(arenaCenter.x + circle.x, groundY + 5f, arenaCenter.z + circle.y);

        if (NavMesh.SamplePosition(desired, out NavMeshHit hit, 10f, NavMesh.AllAreas))
        {
            agent.Warp(hit.position);
            // Ensure we didn't accidentally warp inside the hen warmth.
            if (motherHen != null)
            {
                Vector3 center = motherHen.GetWarmthCenterPosition();
                float warmth = motherHen.warmthRadius;
                float d = Vector3.Distance(agent.transform.position, center);
                if (d <= warmth + 0.01f)
                {
                    Vector3 outDir = (agent.transform.position - center);
                    outDir.y = 0f;
                    if (outDir.sqrMagnitude < 0.0001f) outDir = new Vector3(1f, 0f, 0f);
                    outDir.Normalize();
                    Vector3 safePos = center + new Vector3(outDir.x, 0f, outDir.z) * (warmth + 1f);
                    if (NavMesh.SamplePosition(safePos, out NavMeshHit safeHit, 5f, NavMesh.AllAreas))
                    {
                        agent.Warp(safeHit.position);
                    }
                    else
                    {
                        agent.Warp(safePos);
                    }
                }
            }
        }
        else if (NavMesh.SamplePosition(new Vector3(arenaCenter.x, groundY + 5f, arenaCenter.z), out NavMeshHit centerHit, 10f, NavMesh.AllAreas))
        {
            agent.Warp(centerHit.position);
        }
        else
        {
            Debug.LogError("[Predator] NavMesh.SamplePosition failed entirely — NavMesh may not be baked or arenaCenter is wrong.");
        }

        Invoke(nameof(StartHunting), respawnDelay);
    }

    void StartHunting()
    {
        isHunting = true;
    }

    void SetVisualsVisible(bool visible)
    {
        if (cachedRenderers == null) return;

        for (int i = 0; i < cachedRenderers.Length; i++)
        {
            if (cachedRenderers[i] != null)
                cachedRenderers[i].enabled = visible;
        }
    }
}
