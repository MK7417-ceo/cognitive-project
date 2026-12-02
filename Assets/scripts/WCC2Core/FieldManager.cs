using System.Collections.Generic;
using UnityEngine;

namespace WCC2.Core
{
    public enum FieldTacticPreset
    {
        Attacking,
        Balanced,
        Defensive,
        DeathOvers
    }

    public class FieldManager : MonoBehaviour
    {
        [Header("Fielding Setup")]
        [SerializeField] private FieldTacticPreset currentTactic = FieldTacticPreset.Balanced;
        [SerializeField] private bool isRightHandedBatsman = true;
        [SerializeField] private Transform bowlerStumps;
        [SerializeField] private Transform strikerStumps;

        [Header("Fielder Prefab")]
        [SerializeField] private GameObject fielderPrefab;

        private readonly List<AIFielderController> activeFielders = new List<AIFielderController>(9);
        private AIFielderController chasingFielder;
        private BallHitPhysics chaseBall;

        /// <summary>
        /// True while one fielder is committed to chasing a ball. Item 13:
        /// the legacy FieldingManager checks this and yields, so exactly one
        /// fielder in the whole match chases any given ball.
        /// </summary>
        public bool HasActiveChase => chasingFielder != null && chasingFielder.IsChasing;

        private void Update()
        {
            // The ball can be resolved by someone else while our chaser is
            // still running (keeper catch, legacy fielder pickup, boundary).
            // Call him off instead of letting him sprint at a dead ball.
            if (chaseBall != null && chaseBall.State == BallHitPhysics.BallState.Dead
                && chasingFielder != null
                && chasingFielder.CurrentState == FielderActionState.SprintingToBall)
            {
                Debug.Log("[FieldManager] Ball resolved by another fielder; recalling the chaser.");
                ClearChase();
            }
        }

        private void Start()
        {
            SpawnAndPositionFielders();
        }

        public void SetTacticPreset(FieldTacticPreset preset)
        {
            currentTactic = preset;
            RepositionFielders();
        }

        public void SetBatsmanHandedness(bool rightHanded)
        {
            isRightHandedBatsman = rightHanded;
            RepositionFielders();
        }

        private void SpawnAndPositionFielders()
        {
            if (activeFielders.Count == 0 && fielderPrefab != null)
            {
                for (int i = 0; i < 9; i++)
                {
                    GameObject fGo = Instantiate(fielderPrefab, transform);
                    fGo.name = $"AIFielder_{i + 1}";
                    var controller = fGo.GetComponent<AIFielderController>() ?? fGo.AddComponent<AIFielderController>();
                    activeFielders.Add(controller);
                }
            }
            RepositionFielders();
        }

        public void RepositionFielders()
        {
            Vector3 pitchOrigin = strikerStumps != null ? strikerStumps.position : Vector3.zero;
            float mirrorX = isRightHandedBatsman ? 1.0f : -1.0f;

            Vector3[] positions = GetTacticalPositions(currentTactic, mirrorX, pitchOrigin);

            for (int i = 0; i < activeFielders.Count && i < positions.Length; i++)
            {
                if (activeFielders[i] != null)
                {
                    activeFielders[i].SetHomePosition(positions[i], pitchOrigin);
                }
            }
        }

        private Vector3[] GetTacticalPositions(FieldTacticPreset tactic, float mirrorX, Vector3 origin)
        {
            switch (tactic)
            {
                case FieldTacticPreset.Attacking:
                    return new Vector3[]
                    {
                        origin + new Vector3(3.5f * mirrorX, 0f, -4f),   // 1st Slip
                        origin + new Vector3(5.5f * mirrorX, 0f, -5f),   // 2nd Slip
                        origin + new Vector3(9.0f * mirrorX, 0f, -1.5f), // Gully
                        origin + new Vector3(14.0f * mirrorX, 0f, 6.0f), // Point
                        origin + new Vector3(16.0f * mirrorX, 0f, 15f),  // Cover
                        origin + new Vector3(8.0f * mirrorX, 0f, 22f),   // Mid Off
                        origin + new Vector3(-8.0f * mirrorX, 0f, 22f),  // Mid On
                        origin + new Vector3(-12.0f * mirrorX, 0f, 2f),  // Square Leg
                        origin + new Vector3(-16.0f * mirrorX, 0f, -6f)  // Fine Leg
                    };

                case FieldTacticPreset.Defensive:
                    return new Vector3[]
                    {
                        origin + new Vector3(45.0f * mirrorX, 0f, 18f),  // Deep Point
                        origin + new Vector3(42.0f * mirrorX, 0f, 32f),  // Deep Cover
                        origin + new Vector3(18.0f * mirrorX, 0f, 52f),  // Long Off
                        origin + new Vector3(-18.0f * mirrorX, 0f, 52f), // Long On
                        origin + new Vector3(-42.0f * mirrorX, 0f, 28f), // Deep Mid-Wicket
                        origin + new Vector3(-48.0f * mirrorX, 0f, -2f), // Deep Square Leg
                        origin + new Vector3(-35.0f * mirrorX, 0f, -30f),// Fine Leg Boundary
                        origin + new Vector3(12.0f * mirrorX, 0f, 10f),  // Ring Cover
                        origin + new Vector3(-12.0f * mirrorX, 0f, 10f)  // Ring Mid-Wicket
                    };

                default: // Balanced
                    return new Vector3[]
                    {
                        origin + new Vector3(4.0f * mirrorX, 0f, -4.5f), // 1st Slip
                        origin + new Vector3(15.0f * mirrorX, 0f, 4.0f), // Point
                        origin + new Vector3(18.0f * mirrorX, 0f, 18f),  // Cover
                        origin + new Vector3(10.0f * mirrorX, 0f, 28f),  // Mid Off
                        origin + new Vector3(-10.0f * mirrorX, 0f, 28f), // Mid On
                        origin + new Vector3(-16.0f * mirrorX, 0f, 8f),  // Mid-Wicket
                        origin + new Vector3(-18.0f * mirrorX, 0f, -4f), // Square Leg
                        origin + new Vector3(40.0f * mirrorX, 0f, 35f),  // Sweeper Cover
                        origin + new Vector3(-40.0f * mirrorX, 0f, 30f)  // Deep Mid-Wicket
                    };
            }
        }

        /// <summary>
        /// Selects the closest fielder and dispatches them to intercept the moving ball.
        /// Item 13: exactly ONE fielder is ever dispatched per ball. A second
        /// dispatch while a chase is running is ignored, and only fielders
        /// standing ready at their posts are candidates — a fielder already
        /// sprinting, throwing or returning home is never sent again.
        /// </summary>
        public void DispatchFielders(Vector3 ballCurrentPos, Vector3 ballVelocity)
        {
            DispatchFielders(ballCurrentPos, ballVelocity, null);
        }

        /// <summary>
        /// Same as DispatchFielders, but the live ball is carried along so the
        /// chasing fielder ends the chase with a real pickup (item 13: the
        /// same fielder must catch/pick up the ball, not just run at it).
        /// </summary>
        public void DispatchFielders(Vector3 ballCurrentPos, Vector3 ballVelocity, BallHitPhysics ball)
        {
            if (activeFielders.Count == 0) return;

            // One chase per ball: if a fielder is already after this ball,
            // a later dispatch must not send a second fielder. (Before this
            // fix every dispatch added another sprinting fielder, because
            // the previous one was never cancelled.)
            if (chasingFielder != null && chasingFielder.IsChasing) return;

            // Approximate landing spot in 1.2s
            Vector3 predictedIntercept = ballCurrentPos + ballVelocity * 1.2f;
            predictedIntercept.y = 0f;

            AIFielderController bestFielder = null;
            float minDistance = float.MaxValue;

            foreach (var f in activeFielders)
            {
                if (f == null || !f.IsAvailable) continue;
                float dist = Vector3.Distance(f.transform.position, predictedIntercept);
                if (dist < minDistance)
                {
                    minDistance = dist;
                    bestFielder = f;
                }
            }

            if (bestFielder != null)
            {
                chasingFielder = bestFielder;
                chaseBall = ball;
                Transform throwTarget = bowlerStumps != null ? bowlerStumps : strikerStumps;
                bestFielder.InterceptBall(predictedIntercept, throwTarget != null ? throwTarget.position : Vector3.zero, ball);
                Debug.Log($"[FieldManager] Nearest fielder dispatched: {bestFielder.gameObject.name} (intercept {predictedIntercept}). All other fielders hold their positions.");
            }
        }

        /// <summary>
        /// Calls off the current chase (if any) and sends the chaser back to
        /// his home fielding position.
        /// </summary>
        public void ClearChase()
        {
            if (chasingFielder != null) chasingFielder.RecallToHome();
            chasingFielder = null;
            chaseBall = null;
        }

        /// <summary>
        /// Calls off any chase and returns every fielder to his post.
        /// Called when a new delivery is about to start, so no stale chaser
        /// from the previous ball is still running.
        /// </summary>
        public void RecallAllFielders()
        {
            ClearChase();
            foreach (var f in activeFielders)
            {
                if (f != null && f.IsChasing) f.RecallToHome();
            }
        }
    }
}

