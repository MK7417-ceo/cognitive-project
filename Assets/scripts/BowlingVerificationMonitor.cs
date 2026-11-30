using UnityEngine;
using System.Collections;

/// <summary>
/// Monitors and verifies bowler run-up movement and delivery in real time,
/// logging precise positions, speeds, and ball release trajectories.
/// </summary>
public class BowlingVerificationMonitor : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AutoInit()
    {
        var go = new GameObject("BowlingVerificationMonitor");
        DontDestroyOnLoad(go);
        go.AddComponent<BowlingVerificationMonitor>();
    }

    BowlingManager trackedBowler;
    GameObject trackedBall;
    Vector3 lastBowlerPos;
    int tickCount = 0;

    void Start()
    {
        Debug.Log("[BOWLING MONITOR] Verification Monitor active. Tracking bowler run-up and ball delivery.");
    }

    void Update()
    {
        tickCount++;

        if (trackedBowler == null || !trackedBowler.gameObject.activeInHierarchy)
        {
            var bowlers = FindObjectsByType<BowlingManager>(FindObjectsInactive.Exclude);
            foreach (var b in bowlers)
            {
                if (b != null && b.gameObject.activeInHierarchy && !b.name.StartsWith("Fielder") && !b.name.StartsWith("Umpire"))
                {
                    trackedBowler = b;
                    lastBowlerPos = b.transform.position;
                    Debug.Log($"[BOWLING MONITOR] Active Bowler detected: '{b.gameObject.name}' at {b.transform.position}, BowlerType: {b.currentBowler}");
                    break;
                }
            }
        }

        // Log bowler movement every ~1.0 second (every 60 frames)
        if (trackedBowler != null && tickCount % 60 == 0)
        {
            float deltaMove = Vector3.Distance(trackedBowler.transform.position, lastBowlerPos);
            lastBowlerPos = trackedBowler.transform.position;
            var runUp = trackedBowler.GetComponent<RunUpController>();
            bool isRunning = runUp != null && runUp.isRunning;
            Debug.Log($"[BOWLING MONITOR] Bowler '{trackedBowler.name}' | Position: {trackedBowler.transform.position} | Run-up Active: {isRunning} | Moved in last sec: {deltaMove:F2}m");
        }

        // Track live ball delivery and flight
        if (BallThrower.ActiveMatchBall != null)
        {
            if (trackedBall != BallThrower.ActiveMatchBall)
            {
                trackedBall = BallThrower.ActiveMatchBall;
                var rb = trackedBall.GetComponent<Rigidbody>();
                Vector3 vel = rb != null ? rb.linearVelocity : Vector3.zero;
                float kmh = vel.magnitude * 3.6f;
                Debug.Log($"[BOWLING MONITOR] >>> BALL BOWLED TO BATSMAN! Hand Release Pos: {trackedBall.transform.position}, Speed: {kmh:F1} km/h, Velocity: {vel}");
            }
        }
        else
        {
            trackedBall = null;
        }
    }
}

