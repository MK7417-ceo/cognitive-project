using System;
using System.Collections.Generic;
using UnityEngine;

namespace WCC2.Core
{
    public enum MatchInningState
    {
        PreMatch,
        BowlerRunUp,
        BallInFlight,
        BallInPlay,
        BallSettled,
        OverBreak,
        InningsBreak,
        MatchFinished
    }

    [System.Serializable]
    public struct WagonWheelEntry
    {
        public int BallNumber;
        public CricketShot Shot;
        public TimingQuality Quality;
        public float HitAngleDegrees;
        public float DistanceMeters;
        public int RunsScored;
        public Vector3 LandingPoint;
    }

    public class MatchController : MonoBehaviour
    {
        public static MatchController Instance { get; private set; }

        [Header("Match Settings")]
        [Min(1)] public int totalOvers = 5;
        [Min(1)] public int wicketsPerSide = 10;
        public float boundaryDistanceMeters = 70f; // Real-world boundary (Law 19); keep in sync with CricketMatchManager.boundaryRadius / RealGroundSize.

        [Header("Current Inning Live Scoreboard")]
        public int currentInning = 1;
        public int totalRuns = 0;
        public int wicketsLost = 0;
        public int legalBallsInOver = 0;
        public int completedOvers = 0;
        public int extrasRuns = 0;
        public int targetToWin = 0;

        [Header("Active Match Systems")]
        public BallController activeBall;
        public BattingController strikerBatsman;
        public AIBowlerController activeBowler;
        public FieldManager fieldManager;

        public MatchInningState CurrentState { get; private set; } = MatchInningState.PreMatch;

        // Wagon Wheel history
        public List<WagonWheelEntry> WagonWheelHistory { get; private set; } = new List<WagonWheelEntry>();

        // Public Events
        public event Action<int, int, int, int> OnScoreUpdated; // runs, wickets, overs, balls
        public event Action<string, Color> OnBroadcastBanner;
        public event Action<int> OnOverCompleted;
        public event Action<string> OnMatchEnded;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        private void Start()
        {
            StartNewInnings(1);
        }

        public void StartNewInnings(int inningNumber)
        {
            currentInning = inningNumber;
            totalRuns = 0;
            wicketsLost = 0;
            legalBallsInOver = 0;
            completedOvers = 0;
            extrasRuns = 0;

            CurrentState = MatchInningState.PreMatch;
            OnBroadcastBanner?.Invoke(inningNumber == 1 ? "1ST INNINGS BEGINS" : $"2ND INNINGS: TARGET {targetToWin}", Color.white);
            NotifyScoreboard();

            // Prepare for the first delivery
            Invoke(nameof(PrepareNextDelivery), 2.0f);
        }

        public void PrepareNextDelivery()
        {
            if (CurrentState == MatchInningState.MatchFinished) return;

            // One delivery at a time: this is invoked both by the bootstrapper
            // (~0.5 s after load) and by StartNewInnings (2.0 s invoke). Without
            // this guard the second call re-triggers InitiateDelivery mid
            // run-up, teleporting the bowler back to his mark and restarting
            // the release timer, so the first ball never comes.
            if (CurrentState == MatchInningState.BowlerRunUp) return;

            CurrentState = MatchInningState.BowlerRunUp;

            // Item 13: a new delivery starts with every fielder back at his
            // post — no stale chaser from the previous ball may still be
            // running when the bowler starts his run-up.
            fieldManager?.RecallAllFielders();
            FindAnyObjectByType<FieldingManager>()?.RecallAll();

            if (strikerBatsman != null && activeBall != null)
            {
                strikerBatsman.BindIncomingBall(activeBall);
            }

            if (activeBowler != null)
            {
                activeBowler.InitiateDelivery();
            }
        }

        public void RecordShotOutcome(ShotResult result)
        {
            CurrentState = MatchInningState.BallInPlay;

            // Calculate runs and wagon wheel telemetry
            float hitAngle = Mathf.Atan2(result.ExitVelocity.x, result.ExitVelocity.z) * Mathf.Rad2Deg;
            float projectedDistance = (result.ExitVelocity.sqrMagnitude / 9.81f) * 0.45f;

            int runsScored = 0;
            if (projectedDistance >= boundaryDistanceMeters)
            {
                // Six if aerial loft, Four if grounded bounce
                runsScored = result.ExitVelocity.y > 6f ? 6 : 4;
                OnBroadcastBanner?.Invoke(runsScored == 6 ? "MAXIMUM! SIX RUNS!" : "CRACKING FOUR!", runsScored == 6 ? Color.magenta : Color.green);
            }
            else
            {
                // Runs based on timing and field placement
                if (result.Quality == TimingQuality.Perfect) runsScored = 2;
                else if (result.Quality == TimingQuality.Good) runsScored = 1;
                else runsScored = 0;
            }

            totalRuns += runsScored;

            // Record Wagon Wheel telemetry
            WagonWheelEntry entry = new WagonWheelEntry
            {
                BallNumber = (completedOvers * 6) + legalBallsInOver + 1,
                Shot = result.Shot,
                Quality = result.Quality,
                HitAngleDegrees = hitAngle,
                DistanceMeters = projectedDistance,
                RunsScored = runsScored,
                LandingPoint = result.ExitVelocity.normalized * projectedDistance
            };
            WagonWheelHistory.Add(entry);

            // Pass ball to fielders — but only when a fielder can still get
            // to it. A certain boundary (4/6) needs no chase: sending a
            // fielder after a ball that is already leaving the field is how
            // extra fielders ended up running for no reason.
            // Item 13: the live ball is passed along so the ONE dispatched
            // fielder ends the chase with a real pickup (catch/pick up).
            if (fieldManager != null && activeBall != null && runsScored < 4)
            {
                BallHitPhysics ballPhysics = activeBall.GetComponent<BallHitPhysics>();
                fieldManager.DispatchFielders(activeBall.transform.position, result.ExitVelocity, ballPhysics);
            }

            CompleteDelivery(true, runsScored);
        }

        public void RecordWicket(string dismissalMethod)
        {
            wicketsLost++;
            OnBroadcastBanner?.Invoke($"WICKET! {dismissalMethod.ToUpper()}", Color.red);
            NotifyScoreboard();

            if (wicketsLost >= wicketsPerSide)
            {
                EndInnings();
                return;
            }

            CompleteDelivery(true, 0);
        }

        public void RecordExtra(string extraType, int penaltyRuns, bool isLegalBall)
        {
            totalRuns += penaltyRuns;
            extrasRuns += penaltyRuns;
            OnBroadcastBanner?.Invoke($"{extraType.ToUpper()} (+{penaltyRuns})", Color.yellow);

            NotifyScoreboard();
            CompleteDelivery(isLegalBall, penaltyRuns);
        }

        private void CompleteDelivery(bool isLegalBall, int runs)
        {
            if (isLegalBall)
            {
                legalBallsInOver++;
                if (legalBallsInOver >= 6)
                {
                    legalBallsInOver = 0;
                    completedOvers++;
                    OnOverCompleted?.Invoke(completedOvers);

                    if (completedOvers >= totalOvers)
                    {
                        EndInnings();
                        return;
                    }
                    else
                    {
                        CurrentState = MatchInningState.OverBreak;
                        OnBroadcastBanner?.Invoke($"END OF OVER {completedOvers}", Color.cyan);
                        Invoke(nameof(PrepareNextDelivery), 3.5f);
                        return;
                    }
                }
            }

            // Check chase condition in 2nd innings
            if (currentInning == 2 && totalRuns >= targetToWin)
            {
                EndMatch("CHASING TEAM WON BY " + (wicketsPerSide - wicketsLost) + " WICKETS!");
                return;
            }

            NotifyScoreboard();
            CurrentState = MatchInningState.BallSettled;
            Invoke(nameof(PrepareNextDelivery), 3.0f);
        }

        private void EndInnings()
        {
            if (currentInning == 1)
            {
                targetToWin = totalRuns + 1;
                CurrentState = MatchInningState.InningsBreak;
                OnBroadcastBanner?.Invoke($"INNINGS OVER! TARGET: {targetToWin}", Color.yellow);
                Invoke(nameof(StartSecondInnings), 5.0f);
            }
            else
            {
                if (totalRuns >= targetToWin)
                    EndMatch("CHASING TEAM WON!");
                else if (totalRuns == targetToWin - 1)
                    EndMatch("MATCH TIED!");
                else
                    EndMatch($"DEFENDING TEAM WON BY {(targetToWin - 1) - totalRuns} RUNS!");
            }
        }

        private void StartSecondInnings()
        {
            StartNewInnings(2);
        }

        private void EndMatch(string matchResultSummary)
        {
            CurrentState = MatchInningState.MatchFinished;
            OnBroadcastBanner?.Invoke(matchResultSummary, Color.green);
            OnMatchEnded?.Invoke(matchResultSummary);
            Debug.Log($"[MatchController] {matchResultSummary}");
        }

        private void NotifyScoreboard()
        {
            OnScoreUpdated?.Invoke(totalRuns, wicketsLost, completedOvers, legalBallsInOver);
        }
    }
}

