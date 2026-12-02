using System;
using UnityEngine;
using UnityEngine.AI;

namespace WCC2.Core
{
    public enum FielderActionState
    {
        StationaryReady,
        SprintingToBall,
        SlidingToStop,
        ThrowingToWicket,
        ReturningHome
    }

    public class AIFielderController : MonoBehaviour
    {
        [Header("Fielder Attributes")]
        [SerializeField] private float sprintSpeed = 8.5f;
        [SerializeField] private float returnSpeed = 4.2f;
        [SerializeField] private float pickupDistance = 1.3f;
        [SerializeField] private float throwPowerMs = 28f;

        [Header("Optional NavMesh or Kinematic")]
        [SerializeField] private NavMeshAgent navAgent;
        [SerializeField] private Animator fielderAnimator;

        public FielderActionState CurrentState { get; private set; } = FielderActionState.StationaryReady;

        /// <summary>True only while standing ready at the home fielding position.</summary>
        public bool IsAvailable => CurrentState == FielderActionState.StationaryReady;

        /// <summary>
        /// True while this fielder is committed to a chase (running, stopping or
        /// throwing). Item 13: only one fielder may be chasing a ball at a time,
        /// so a fielder in this state is never picked for a new dispatch.
        /// </summary>
        public bool IsChasing => CurrentState == FielderActionState.SprintingToBall
            || CurrentState == FielderActionState.SlidingToStop
            || CurrentState == FielderActionState.ThrowingToWicket;

        private Vector3 homePosition;
        private Vector3 targetBallIntercept;
        private Vector3 targetStumpsPosition;

        /// <summary>The live ball this fielder was sent after (may be null for old callers).</summary>
        private BallHitPhysics chaseBall;

        public event Action<Vector3> OnBallThrown;

        private void Awake()
        {
            if (navAgent == null) navAgent = GetComponent<NavMeshAgent>();
            if (fielderAnimator == null) fielderAnimator = GetComponentInChildren<Animator>();

            if (navAgent != null)
            {
                navAgent.speed = sprintSpeed;
                navAgent.stoppingDistance = 0.5f;
            }
        }

        public void SetHomePosition(Vector3 home, Vector3 pitchFacing)
        {
            homePosition = home;
            transform.position = home;

            Vector3 lookDir = pitchFacing - home;
            lookDir.y = 0f;
            if (lookDir.sqrMagnitude > 0.01f)
            {
                transform.rotation = Quaternion.LookRotation(lookDir);
            }

            CurrentState = FielderActionState.StationaryReady;
        }

        public void InterceptBall(Vector3 interceptPoint, Vector3 stumpsTarget)
        {
            InterceptBall(interceptPoint, stumpsTarget, null);
        }

        /// <summary>
        /// Sends this fielder after the ball. Pass the live ball so the chase
        /// ends with a real pickup (item 13: "bhage" means wahi use pakde —
        /// the chasing fielder must catch/pick up the ball himself).
        /// </summary>
        public void InterceptBall(Vector3 interceptPoint, Vector3 stumpsTarget, BallHitPhysics ball)
        {
            targetBallIntercept = interceptPoint;
            targetStumpsPosition = stumpsTarget;
            chaseBall = ball;
            CurrentState = FielderActionState.SprintingToBall;

            if (navAgent != null && navAgent.isOnNavMesh)
            {
                navAgent.speed = sprintSpeed;
                navAgent.SetDestination(interceptPoint);
            }

            if (fielderAnimator != null)
            {
                fielderAnimator.SetBool("IsRunning", true);
            }
        }

        /// <summary>
        /// Calls off a chase: the fielder stops where he is and stands ready.
        /// Used when the ball was resolved by someone else (keeper / the other
        /// fielding system) so he does not keep sprinting at a dead ball.
        /// </summary>
        public void CancelIntercept()
        {
            CancelInvoke(nameof(BeginReturnHome));
            chaseBall = null;

            if (navAgent != null && navAgent.isOnNavMesh)
                navAgent.ResetPath();

            if (fielderAnimator != null)
                fielderAnimator.SetBool("IsRunning", false);

            CurrentState = FielderActionState.StationaryReady;
        }

        /// <summary>
        /// Calls off a chase and sends the fielder back to his home fielding
        /// position (e.g. a new delivery is about to start).
        /// </summary>
        public void RecallToHome()
        {
            CancelIntercept();
            BeginReturnHome();
        }

        private void Update()
        {
            switch (CurrentState)
            {
                case FielderActionState.SprintingToBall:
                    HandleSprinting();
                    break;

                case FielderActionState.ReturningHome:
                    HandleReturning();
                    break;
            }
        }

        private void HandleSprinting()
        {
            // Item 13: home in on the LIVE ball, not only on the intercept
            // point predicted at dispatch time. A fixed 1.2 s prediction goes
            // stale after a bounce or deflection, and the fielder would run
            // to an empty spot while the ball rolls somewhere else.
            if (chaseBall != null && chaseBall.State != BallHitPhysics.BallState.Dead)
            {
                Rigidbody ballBody = chaseBall.GetComponent<Rigidbody>();
                Vector3 ballVelocity = ballBody != null ? ballBody.linearVelocity : Vector3.zero;
                Vector3 liveIntercept = chaseBall.transform.position + ballVelocity * 0.5f;
                liveIntercept.y = 0f;
                if (Vector3.Distance(liveIntercept, targetBallIntercept) > 0.5f)
                {
                    targetBallIntercept = liveIntercept;
                    if (navAgent != null && navAgent.isOnNavMesh)
                        navAgent.SetDestination(targetBallIntercept);
                }
            }

            float distToIntercept = Vector3.Distance(transform.position, targetBallIntercept);

            // Kinematic fallback if NavMesh is absent or off-mesh
            if (navAgent == null || !navAgent.isOnNavMesh)
            {
                Vector3 moveDir = (targetBallIntercept - transform.position).normalized;
                moveDir.y = 0f;
                if (moveDir.sqrMagnitude > 0.01f)
                {
                    transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(moveDir), 10f * Time.deltaTime);
                    transform.position = Vector3.MoveTowards(transform.position, targetBallIntercept, sprintSpeed * Time.deltaTime);
                }
            }

            if (distToIntercept <= pickupDistance)
            {
                ExecutePickupAndThrow();
            }
        }

        private void ExecutePickupAndThrow()
        {
            CurrentState = FielderActionState.ThrowingToWicket;

            if (navAgent != null && navAgent.isOnNavMesh)
                navAgent.ResetPath();

            if (fielderAnimator != null)
            {
                fielderAnimator.SetBool("IsRunning", false);
                fielderAnimator.SetTrigger("PickAndThrow");
            }

            // Item 13: the chase ends with a REAL pickup, not a phantom throw.
            // Before this fix the fielder never touched the ball object at all
            // (OnBallThrown had no subscriber), so the ball stayed live and
            // the other fielding system sent another fielder after it too.
            // Same Law 33 rule as DynamicFielder/WicketKeeper: read
            // WouldBeCaughtOut BEFORE MarkCaught(), which sets the ball Dead.
            bool pickedUp = false;
            bool caughtOut = false;
            bool runOut = false;
            if (chaseBall != null && chaseBall.State != BallHitPhysics.BallState.Dead)
            {
                // Never "catch" a ball the fielder did not actually reach:
                // the intercept is only a prediction, so the ball may have
                // rolled past him. In that case the chase has failed — he
                // returns home and the ball stays live for the next play.
                float ballDistance = Vector3.Distance(transform.position, chaseBall.transform.position);
                if (ballDistance <= pickupDistance + 1.0f)
                {
                    caughtOut = chaseBall.WouldBeCaughtOut;
                    runOut = chaseBall.MarkCaught();
                    chaseBall.transform.SetParent(transform, true);
                    pickedUp = true;
                }
                else
                {
                    Debug.Log($"AIFielderController: {gameObject.name} reached the intercept but the ball is {ballDistance:F1} m away; no pickup.");
                }
            }
            else if (chaseBall == null)
            {
                Debug.LogWarning("AIFielderController: reached the intercept but no ball was dispatched with it; returning home without a pickup.");
            }
            // Else: someone else (keeper / legacy fielder) already resolved
            // the ball — do not touch it again.

            if (pickedUp)
            {
                if (CricketMatchManager.Instance != null)
                {
                    if (runOut)
                        CricketMatchManager.Instance.ShowMessage("RUN OUT!", Color.green);
                    else if (caughtOut)
                        CricketMatchManager.Instance.ShowMessage("CAUGHT!", Color.green);
                    else
                        CricketMatchManager.Instance.ShowMessage("FIELDED!", Color.green);
                }
                Debug.Log($"AIFielderController: {gameObject.name} picked up the ball. caughtOut={caughtOut} runOut={runOut}");
            }

            chaseBall = null;

            // No pickup happened (ball resolved elsewhere, or the fielder
            // reached the intercept without the ball being in reach): there
            // is nothing to throw, so return home instead of firing a
            // phantom throw at the stumps.
            if (!pickedUp)
            {
                Invoke(nameof(BeginReturnHome), 1.5f);
                return;
            }

            // A caught-out or run-out ball is dead: the play is over, so the
            // fielder must NOT throw it back to the stumps. Only a clean
            // field is followed by the throw back.
            if (caughtOut || runOut)
            {
                Invoke(nameof(BeginReturnHome), 1.5f);
                return;
            }

            // Aim facing toward stumps
            Vector3 throwDir = (targetStumpsPosition - transform.position).normalized;
            throwDir.y = 0f;
            if (throwDir.sqrMagnitude > 0.01f)
            {
                transform.rotation = Quaternion.LookRotation(throwDir);
            }

            // Calculate ballistic parabolic throw velocity to stumps
            Vector3 throwVelocity = CalculateBallisticThrow(transform.position + Vector3.up * 1.2f, targetStumpsPosition, throwPowerMs);

            OnBallThrown?.Invoke(throwVelocity);

            // Return to home position after 1.5 seconds
            Invoke(nameof(BeginReturnHome), 1.5f);
        }

        private Vector3 CalculateBallisticThrow(Vector3 start, Vector3 target, float speed)
        {
            Vector3 displacement = target - start;
            Vector3 horizontal = new Vector3(displacement.x, 0f, displacement.z);
            float dist = horizontal.magnitude;
            float time = Mathf.Max(0.5f, dist / speed);

            float vx = horizontal.x / time;
            float vz = horizontal.z / time;
            float vy = (displacement.y - 0.5f * Physics.gravity.y * time * time) / time;

            return new Vector3(vx, vy, vz);
        }

        private void BeginReturnHome()
        {
            CurrentState = FielderActionState.ReturningHome;

            if (navAgent != null && navAgent.isOnNavMesh)
            {
                navAgent.speed = returnSpeed;
                navAgent.SetDestination(homePosition);
            }

            if (fielderAnimator != null)
            {
                fielderAnimator.SetBool("IsRunning", true);
            }
        }

        private void HandleReturning()
        {
            float distToHome = Vector3.Distance(transform.position, homePosition);

            if (navAgent == null || !navAgent.isOnNavMesh)
            {
                transform.position = Vector3.MoveTowards(transform.position, homePosition, returnSpeed * Time.deltaTime);
            }

            if (distToHome <= 0.3f)
            {
                CurrentState = FielderActionState.StationaryReady;
                if (fielderAnimator != null) fielderAnimator.SetBool("IsRunning", false);
            }
        }
    }
}

