using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using System.Collections.Generic;
using System.Linq;

public class EvolutionManager : MonoBehaviour
{
    [Header("Simulation Settings")]
    public int populationSize = 20;
    [Tooltip("Max steps per episode. Must be > 0 for generation to end without a predator.")]
    public int maxEpisodeSteps = 10000;

    [Header("Predator")]
    [Tooltip("Optional: assign the fox root GameObject if present (used to locate the PredatorController).")]
    public GameObject foxRootObject;

    [Header("References")]
    public GameObject chickPrefab; // Assign if spawning new
    public Transform spawnPoint; // Where to respawn chicks
    public MotherHen motherHen;
    public PredatorController predator;
    [Tooltip("World-space center of the arena. Must match the ground plane center.")]
    public Vector3 arenaCenter = Vector3.zero;

    [Header("Logging")]
    public GenerationStatsLogger statsLogger;

    // State
    private List<ChickAgent> currentPopulation = new List<ChickAgent>();
    private List<Vector3> initialPositions = new List<Vector3>();
    private List<Quaternion> initialRotations = new List<Quaternion>();
    private int finishedAgents = 0;
    private int currentGeneration = 1;

    void Start()
    {
        // Auto-find the logger on this same GameObject if not manually assigned
        if (statsLogger == null)
            statsLogger = GetComponent<GenerationStatsLogger>();

        // Find pre-placed chicks
        ChickAgent[] found = FindObjectsByType<ChickAgent>(FindObjectsSortMode.None);
        if (found.Length > 0)
        {
            currentPopulation.AddRange(found);
            foreach (var chick in currentPopulation)
            {
                // Record scene-placed starting transform before anything moves
                initialPositions.Add(chick.transform.position);
                initialRotations.Add(chick.transform.rotation);

                chick.evolutionManager = this;
                // Always sync live references from manager to avoid stale prefab links.
                chick.motherHen = motherHen;
                chick.predator = predator;
                chick.MaxStep = maxEpisodeSteps;
            }
        }
        else if (chickPrefab != null && spawnPoint != null)
        {
            SpawnInitialPopulation();
        }
        else
        {
            Debug.LogWarning("No chicks found and no prefab/spawnpoint assigned!");
        }

        // If the predator component wasn't explicitly assigned but a fox root was,
        // try to locate the PredatorController under the root so we can schedule
        // a random spawn even when the root object is managed by the inspector.
        if (predator == null && foxRootObject != null)
        {
            predator = foxRootObject.GetComponentInChildren<PredatorController>(includeInactive: true);
        }

        // Ensure PredatorController knows about the MotherHen so it can avoid
        // the warmth radius (prevents the fox entering the safe zone).
        if (predator != null && motherHen != null)
        {
            predator.motherHen = motherHen;
        }

        // If predator supports random spawning, schedule it now (force-activate
        // so scheduling works even if the root was inactive in the scene).
        if (predator != null && predator.randomSpawnDuringEpisode)
        {
            predator.ScheduleRandomSpawn(forceActivate: true);
        }
        else if (predator != null)
        {
            predator.gameObject.SetActive(true);
        }

        Debug.Log($"Generation {currentGeneration} started with {currentPopulation.Count} agents.");
    }

    void SpawnInitialPopulation()
    {
        for (int i = 0; i < populationSize; i++)
        {
            GameObject go = Instantiate(chickPrefab, spawnPoint.position, Quaternion.identity);
            ChickAgent agent = go.GetComponent<ChickAgent>();
            agent.evolutionManager = this;
            agent.motherHen = motherHen;
            agent.predator = predator;
            agent.MaxStep = maxEpisodeSteps;
            currentPopulation.Add(agent);
        }
    }

    public void RecordFitness(ChickAgent agent)
    {
        finishedAgents++;
        if (finishedAgents >= currentPopulation.Count)
        {
            // Delay slightly or end immediately
            Invoke(nameof(EndGeneration), 0.1f);
        }
    }

    void EndGeneration()
    {
        Debug.Log($"Generation {currentGeneration} ended.");

        if (statsLogger != null)
            statsLogger.LogGeneration(currentGeneration, currentPopulation, CalculateFitness);

        currentGeneration++;
        finishedAgents = 0;

        // Re-enable all chicks and reset them for the next generation
        foreach (var chick in currentPopulation)
        {
            if (chick != null)
            {
                chick.gameObject.SetActive(true);
                // Reset position and rotation to initial state
                int index = currentPopulation.IndexOf(chick);
                if (index >= 0 && index < initialPositions.Count)
                {
                    chick.transform.position = initialPositions[index];
                    chick.transform.rotation = initialRotations[index];
                }
                // Trigger OnEpisodeBegin via Agent lifecycle
                chick.OnEpisodeBegin();
            }
        }

        Debug.Log($"Generation {currentGeneration} started with {currentPopulation.Count} agents.");
    }

    float CalculateFitness(ChickAgent chick)
    {
        float fitness = 0f;
        fitness += chick.storedCumulativeReward;
        // fitness += chick.storedSurvived ? 20f : 0f; // disabled: survival AddReward is currently commented out
        fitness += chick.storedFoodCollected * 8f;
        fitness += chick.storedTimeNearMother * 0.004f;
        // fitness -= chick.storedTimeAloneInAlarm * 0.02f; // disabled: alarm AddReward is currently commented out
        return Mathf.Max(0f, fitness);
    }
}
