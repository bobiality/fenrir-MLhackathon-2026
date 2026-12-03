// TRAINING-ONLY scene helper (never on a robot or arena prefab): puts our home arena into SOME training environments only,
// via the organizers' public AIJamManager.UseTeamArena, so the policy keeps seeing the neutral arena too
// (tournament: 1 of 3 rounds on our arena, the others neutral / opponent's). Runs in Awake = before AIJamManager.Start,
// so the arena exists before the robots (as AIJamManager requires). AIJamManager.teamArenaPrefab stays null.
using System.Linq;
using UnityEngine;

[DefaultExecutionOrder(-100)]
public class HomeArenaMixer : MonoBehaviour {
    public GameObject arenaPrefab;
    public string[] environmentNames = { "Environment 2A", "Environment 2B" };

    void Awake() {
        if (arenaPrefab == null) return;
        int n = 0;
        foreach (var env in GameObject.FindGameObjectsWithTag("Environment").Where(e => environmentNames.Contains(e.name))) {
            if (AIJamManager.UseTeamArena(env, arenaPrefab) != null) n++;
        }
        Debug.Log($"[HomeArenaMixer] {arenaPrefab.name} in {n} environments");
    }
}
