using UnityEngine;
using Unity.MLAgents;
using System.Collections.Generic;
using System.Text;
using System.IO;

/// <summary>
/// Logs per-generation evolution statistics to a CSV file and to TensorBoard
/// via the ML-Agents StatsRecorder. Attach this to the EvolutionManager
/// GameObject and assign it in the EvolutionManager inspector.
/// </summary>
public class GenerationStatsLogger : MonoBehaviour
{
    [Header("Output Settings")]
    [Tooltip("Optional absolute path for the CSV log. Leave empty to auto-write under results/<run-id>/generation_stats.csv when available.")]
    public string csvAbsolutePath = "";

    private string csvFullPath;
    private bool headerWritten = false;

    string ResolveDefaultCsvPath()
    {
        string resultsDir = System.Environment.GetEnvironmentVariable("CHICK_SIM_RESULTS_DIR");
        if (string.IsNullOrEmpty(resultsDir))
        {
#if UNITY_EDITOR
            resultsDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "results"));
#else
            resultsDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "results"));
#endif
        }

        string runId = System.Environment.GetEnvironmentVariable("CHICK_SIM_RUN_ID");
        if (string.IsNullOrEmpty(runId))
            runId = "default_run";

        return Path.Combine(resultsDir, runId, "generation_stats.csv");
    }

    void Awake()
    {
        if (!string.IsNullOrEmpty(csvAbsolutePath))
        {
            csvFullPath = csvAbsolutePath;
        }
        else
        {
            csvFullPath = ResolveDefaultCsvPath();
        }

        // Ensure output directory exists
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(csvFullPath));
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[GenerationStatsLogger] Could not create directory for {csvFullPath}: {e.Message}. Falling back to results directory next to the build.");
            csvFullPath = ResolveDefaultCsvPath();
        }

        Debug.Log($"[GenerationStatsLogger] CSV output path: {csvFullPath}");
    }

    /// <summary>
    /// Called by EvolutionManager at the end of every generation.
    /// </summary>
    public void LogGeneration(int generation, List<ChickAgent> population, System.Func<ChickAgent, float> fitnessFunc)
    {
        if (population == null || population.Count == 0) return;

        // ---- Compute aggregate stats ----
        int count = population.Count;
        float sumFitness = 0f, maxFitness = float.MinValue, minFitness = float.MaxValue;
        float sumSurvived = 0f;
        float sumFood = 0f;
        float sumTimeNearMother = 0f;
        float sumTimeAloneInAlarm = 0f;
        float sumReward = 0f;
        float sumMotherDist = 0f;
        float sumPredatorDist = 0f;

        foreach (var chick in population)
        {
            float fit = fitnessFunc(chick);
            sumFitness += fit;
            if (fit > maxFitness) maxFitness = fit;
            if (fit < minFitness) minFitness = fit;

            // Use the snapshot fields recorded in FinishEpisode() so that
            // generation-level logging occurs after episodes have finished
            // and working vars have been reset.
            sumSurvived += chick.storedSurvived ? 1f : 0f;
            sumFood += chick.storedFoodCollected;
            sumTimeNearMother += chick.storedTimeNearMother;
            sumTimeAloneInAlarm += chick.storedTimeAloneInAlarm;
            sumReward += chick.storedCumulativeReward;

            // Observation snapshots (may be equal to observationDistanceRange when missing)
            sumMotherDist += chick.storedMotherDist;
            sumPredatorDist += chick.storedPredatorDist;
        }

        float meanFitness = sumFitness / count;
        float survivalRate = sumSurvived / count;
        float meanFood = sumFood / count;
        float meanTimeNearMother = sumTimeNearMother / count;
        float meanTimeAloneInAlarm = sumTimeAloneInAlarm / count;
        float meanReward = sumReward / count;
        float meanMotherDist = sumMotherDist / count;
        float meanPredatorDist = sumPredatorDist / count;

        // ---- Write to TensorBoard via StatsRecorder ----
        var stats = Academy.Instance.StatsRecorder;
        stats.Add("Evolution/MeanFitness", meanFitness);
        stats.Add("Evolution/MaxFitness", maxFitness);
        stats.Add("Evolution/MinFitness", minFitness);
        stats.Add("Evolution/SurvivalRate", survivalRate);
        stats.Add("Evolution/MeanFoodCollected", meanFood);
        stats.Add("Evolution/MeanTimeNearMother", meanTimeNearMother);
        stats.Add("Evolution/MeanTimeAloneInAlarm", meanTimeAloneInAlarm);
        stats.Add("Evolution/MeanEpisodeReward", meanReward);
        stats.Add("Evolution/MeanMotherDistance", meanMotherDist);
        stats.Add("Evolution/MeanPredatorDistance", meanPredatorDist);

        // ---- Write CSV row ----
        try
        {
            WriteCSVRow(
                generation, count, meanFitness, maxFitness, minFitness, survivalRate,
                meanFood, meanTimeNearMother, meanTimeAloneInAlarm, meanReward,
                meanMotherDist, meanPredatorDist
            );
        }
        catch (System.Exception e)
        {
            // If the configured path is denied, retry in persistentDataPath
            Debug.LogWarning($"[GenerationStatsLogger] Write failed ({e.Message}). Retrying next to executable.");
            csvFullPath = Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath, ".."))  , "generation_stats.csv");
            headerWritten = false;
            WriteCSVRow(
                generation, count, meanFitness, maxFitness, minFitness, survivalRate,
                meanFood, meanTimeNearMother, meanTimeAloneInAlarm, meanReward,
                meanMotherDist, meanPredatorDist
            );
        }

        Debug.Log($"[Gen {generation}] Mean Fitness: {meanFitness:F2} | Max: {maxFitness:F2} | Survival: {survivalRate:P0} | Food: {meanFood:F2}");
    }

    void WriteCSVRow(
        int gen, int count,
        float meanFit, float maxFit, float minFit, float survivalRate,
        float meanFood, float meanNearMother, float meanAloneAlarm, float meanReward,
        float meanMotherDist, float meanPredatorDist)
    {
        bool fileExists = File.Exists(csvFullPath);

        using (StreamWriter sw = new StreamWriter(csvFullPath, append: true))
        {
            // Write header once
            if (!fileExists || !headerWritten)
            {
                sw.WriteLine(
                    "generation,population_size," +
                    "mean_fitness,max_fitness,min_fitness,survival_rate," +
                    "mean_food_collected,mean_time_near_mother,mean_time_alone_in_alarm,mean_episode_reward," +
                    "mean_mother_distance,mean_predator_distance"
                );
                headerWritten = true;
            }

            sw.WriteLine(
                $"{gen},{count}," +
                $"{meanFit:F4},{maxFit:F4},{minFit:F4},{survivalRate:F4}," +
                $"{meanFood:F4},{meanNearMother:F4},{meanAloneAlarm:F4},{meanReward:F4},{meanMotherDist:F4},{meanPredatorDist:F4}"
            );
        }
    }
}
