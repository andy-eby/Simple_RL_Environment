using UnityEngine;
using UnityEngine.AI;
using System.Collections.Generic;

public class Food : MonoBehaviour
{
    // Static list for efficient access by agents
    public static List<Food> ActiveFoods = new List<Food>();

    [Tooltip("Time in seconds before food respawns after being collected")]
    public float respawnTime = 5f;

    [Tooltip("Half-size of random respawn square around world origin on X/Z. Increase this for large arenas.")]
    public float spawnRange = 90f;
    [Tooltip("World-space Y height to search from when snapping to ground. Set to just above your ground plane.")]
    public float spawnSearchHeight = 5f;

    private Collider[] cols;
    private Renderer[] rends;
    private bool isCollected = false;

    void Awake()
    {
        // GetComponentsInChildren catches renderers/colliders on this object
        // AND any child mesh objects (e.g. imported models with child meshes)
        cols  = GetComponentsInChildren<Collider>();
        rends = GetComponentsInChildren<Renderer>();
    }

    void Start()
    {
        // Random start position?
        Respawn();
    }

    void OnEnable()
    {
        if (!isCollected)
        {
            if (!ActiveFoods.Contains(this)) ActiveFoods.Add(this);
        }
    }

    void OnDisable()
    {
        if (ActiveFoods.Contains(this)) ActiveFoods.Remove(this);
    }

    public void Collect()
    {
        if (isCollected) return;

        isCollected = true;
        if (ActiveFoods.Contains(this)) ActiveFoods.Remove(this);

        // Hide visuals and disable collision
        foreach (var c in cols)  c.enabled = false;
        foreach (var r in rends) r.enabled = false;

        // Schedule respawn
        Invoke(nameof(Respawn), respawnTime);
    }

    void Respawn()
    {
        isCollected = false;
        
        // Randomize XZ position, then snap Y down to the NavMesh surface
        float x = Random.Range(-spawnRange, spawnRange);
        float z = Random.Range(-spawnRange, spawnRange);
        Vector3 desired = new Vector3(x, spawnSearchHeight, z);

        if (NavMesh.SamplePosition(desired, out NavMeshHit hit, spawnSearchHeight + 2f, NavMesh.AllAreas))
            transform.position = hit.position + Vector3.up * 0.3f; // Sit just above the surface
        else
            transform.position = desired; // Fallback

        foreach (var c in cols)  c.enabled = true;
        foreach (var r in rends) r.enabled = true;

        if (!ActiveFoods.Contains(this)) ActiveFoods.Add(this);
    }
}
