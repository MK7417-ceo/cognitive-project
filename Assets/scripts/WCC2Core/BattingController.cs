using System;
using UnityEngine;

namespace WCC2.Core
{
    public enum Footwork
    {
        FrontFoot,
        BackFoot
    }

    public enum ElevationType
    {
        Grounded,
        Lofted
    }

    public enum TimingQuality
    {
        Perfect,
        Good,
        Early,
        Late,
        Edge,
        Missed
    }

    public enum CricketShot
    {
        StraightDrive,
        CoverDrive,
        SquareCut,
        LateCut,
        OnDrive,
        PullShot,
        HookShot,
        LegGlance,
        HelicopterShot,
        Dilscoop,
        UpperCut
    }

    public struct ShotResult
    {
        public CricketShot Shot;
        public TimingQuality Quality;
        public float TimingOffsetMs;
        public Vector3 ExitVelocity;
        public bool IsEdge;
    }

    public class BattingController : MonoBehaviour
    {
        [Header("Animator & Transform References")]
        [SerializeField] private Animator batsmanAnimator;
        [SerializeField] private Transform batImpactTransform;
        [SerializeField] private Transform poppingCreaseMarker;

        [Header("Timing Windows (Milliseconds)")]
        [Tooltip("Allowed deviation for a Perfect sweet-spot contact (+/- ms).")]
        [SerializeField] private float perfectWindowMs = 25f;
        [Tooltip("Allowed deviation for a Good contact (+/- ms).")]
        [SerializeField] private float goodWindowMs = 65f;
        [Tooltip("Max deviation before shot results in edge or miss (+/- ms).")]
        [SerializeField] private float maxTimingWindowMs = 120f;

        [Header("Shot Power & Physics Tuning")]
        [Tooltip("Base bat swing speed in m/s (~32-40 m/s for elite strokeplay).")]
        [SerializeField] private float baseBatSpeedMs = 36f;
        [Tooltip("Restitution factor between willow bat blade and leather ball.")]
        [SerializeField] private float batRestitution = 0.62f;
        [Tooltip("Launch elevation angle in degrees for Grounded strokes.")]
        [SerializeField] private float groundedLaunchAngle = 6f;
        [Tooltip("Launch elevation angle in degrees for Lofted strokes.")]
        [SerializeField] private float loftedLaunchAngle = 28f;

        [Header("Mobile Swipe Input Parameters")]
        [SerializeField] private float minSwipeDistancePixels = 40f;

        // Input Tracking State
        private Vector2 touchStartPos;
        private bool isTrackingTouch = false;
        private Footwork selectedFootwork = Footwork.FrontFoot;
        private ElevationType selectedElevation = ElevationType.Grounded;

        // Active Delivery Reference
        private BallController activeBall;

        // Events
        public event Action<ShotResult> OnShotPlayed;
        public event Action<TimingQuality> OnTimingEvaluated;

        private void Update()
        {
            HandleMobileInput();
            HandleKeyboardDebugInput();
        }

        public void BindIncomingBall(BallController ball)
        {
            activeBall = ball;
        }

        #region Input Processing

        private void HandleMobileInput()
        {
            // Touch Swipe (Mobile)
            if (Input.touchCount > 0)
            {
                Touch touch = Input.GetTouch(0);

                if (touch.phase == TouchPhase.Began)
                {
                    touchStartPos = touch.position;
                    isTrackingTouch = true;
                }
                else if (touch.phase == TouchPhase.Ended && isTrackingTouch)
                {
                    isTrackingTouch = false;
                    Vector2 swipeDelta = touch.position - touchStartPos;

                    if (swipeDelta.magnitude >= minSwipeDistancePixels)
                    {
                        ExecuteSwipeShot(swipeDelta.normalized);
                    }
                }
            }
            // Mouse Drag Swipe (Unity Editor / PC Play Mode)
            else
            {
                if (Input.GetMouseButtonDown(0))
                {
                    touchStartPos = Input.mousePosition;
                    isTrackingTouch = true;
                }
                else if (Input.GetMouseButtonUp(0) && isTrackingTouch)
                {
                    isTrackingTouch = false;
                    Vector2 swipeDelta = (Vector2)Input.mousePosition - touchStartPos;
                    if (swipeDelta.magnitude >= minSwipeDistancePixels)
                    {
                        ExecuteSwipeShot(swipeDelta.normalized);
                    }
                }
            }
        }

        private void HandleKeyboardDebugInput()
        {
            // Arrow Keys or WASD for quick stroke execution in Unity Editor
            if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W))
                ExecuteSwipeShot(Vector2.up); // Straight Drive
            else if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.D))
                ExecuteSwipeShot(new Vector2(0.8f, 0.6f)); // Cover Drive
            else if (Input.GetKeyDown(KeyCode.LeftArrow) || Input.GetKeyDown(KeyCode.A))
                ExecuteSwipeShot(new Vector2(-0.8f, 0.6f)); // On Drive / Pull
            else if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S))
                ExecuteSwipeShot(Vector2.down); // Defensive / Backfoot Cut

            // Toggle Lofted / Grounded via L key or Spacebar
            if (Input.GetKeyDown(KeyCode.L) || Input.GetKeyDown(KeyCode.Space))
                ToggleElevation();

            // Toggle Front / Back Foot via F key or LeftShift
            if (Input.GetKeyDown(KeyCode.F) || Input.GetKeyDown(KeyCode.LeftShift))
                ToggleFootwork();
        }

        public void SetFootwork(Footwork footwork) => selectedFootwork = footwork;
        public void SetElevation(ElevationType elevation) => selectedElevation = elevation;
        public void ToggleElevation() => selectedElevation = selectedElevation == ElevationType.Grounded ? ElevationType.Lofted : ElevationType.Grounded;
        public void ToggleFootwork() => selectedFootwork = selectedFootwork == Footwork.FrontFoot ? Footwork.BackFoot : Footwork.FrontFoot;

        #endregion

        #region Shot Execution & Timing Engine

        /// <summary>
        /// Maps directional swipe vector to a specific cricket stroke and calculates impact.
        /// </summary>
        public void ExecuteSwipeShot(Vector2 swipeDir)
        {
            CricketShot shot = ClassifyShot(swipeDir, selectedFootwork);

            // Trigger Mecanim Animator BlendTree / Trigger
            TriggerShotAnimation(shot, selectedFootwork, selectedElevation);

            // If a live ball is incoming, evaluate timing and execute contact
            if (activeBall != null && activeBall.Phase != BallPhase.Dead && activeBall.Phase != BallPhase.InHand)
            {
                TimingResult timing = EvaluateTiming(activeBall);
                ShotResult result = ComputeShotPhysics(shot, timing, activeBall);

                // Transfer calculated exit velocity to ball
                activeBall.ApplyBatImpulse(result.ExitVelocity, 1.0f);
                MetaQuestVRManager.Instance?.TriggerBatHaptics(result.Quality == TimingQuality.Perfect ? 1.0f : 0.7f, 0.15f);

                OnTimingEvaluated?.Invoke(timing.Quality);
                OnShotPlayed?.Invoke(result);
            }
        }

        private CricketShot ClassifyShot(Vector2 swipeDir, Footwork foot)
        {
            float angle = Mathf.Atan2(swipeDir.y, swipeDir.x) * Mathf.Rad2Deg;

            // 8-Directional Radial Classification (assuming right-handed batsman)
            if (angle >= 67.5f && angle < 112.5f)
            {
                return CricketShot.StraightDrive; // Swipe Up
            }
            else if (angle >= 22.5f && angle < 67.5f)
            {
                return CricketShot.CoverDrive; // Swipe Up-Right (Off Side)
            }
            else if (angle >= -22.5f && angle < 22.5f)
            {
                return foot == Footwork.BackFoot ? CricketShot.SquareCut : CricketShot.LateCut; // Lateral Right
            }
            else if (angle >= -67.5f && angle < -22.5f)
            {
                return CricketShot.LateCut;
            }
            else if (angle >= 112.5f && angle < 157.5f)
            {
                return foot == Footwork.BackFoot ? CricketShot.PullShot : CricketShot.OnDrive; // Swipe Up-Left (Leg Side)
            }
            else if (angle >= 157.5f || angle < -157.5f)
            {
                return foot == Footwork.BackFoot ? CricketShot.HookShot : CricketShot.LegGlance; // Lateral Left
            }
            else
            {
                return CricketShot.StraightDrive;
            }
        }

        private struct TimingResult
        {
            public TimingQuality Quality;
            public float OffsetMs;
            public float PowerFactor;
            public float DeviationDegrees;
            public bool IsEdge;
        }

        /// <summary>
        /// Hybrid Trigger Zone + Arrival Offset calculation.
        /// Compares the instantaneous ball distance from the crease to the arrival time.
        /// </summary>
        private TimingResult EvaluateTiming(BallController ball)
        {
            Vector3 impactOrigin = batImpactTransform != null ? batImpactTransform.position : transform.position;
            Vector3 ballPos = ball.transform.position;
            Vector3 ballVel = ball.Velocity;

            // 3D vector from ball to bat impact zone
            Vector3 toImpact = impactOrigin - ballPos;
            float dist = toImpact.magnitude;
            float approachSpeed = Vector3.Dot(ballVel, toImpact.normalized);

            if (approachSpeed < 1.0f) approachSpeed = ballVel.magnitude;
            if (approachSpeed < 1.0f) approachSpeed = 28f;

            // Time in milliseconds until ball reaches ideal bat apex point
            float timeToArrivalMs = (dist / approachSpeed) * 1000f;

            // If ball has already flown past the batsman, timing offset is negative (late)
            if (Vector3.Dot(ballVel, toImpact) < 0f)
            {
                timeToArrivalMs = -timeToArrivalMs;
            }

            // Ideal impact happens when timeToArrivalMs is close to zero
            float offsetMs = timeToArrivalMs;
            float absOffset = Mathf.Abs(offsetMs);

            TimingResult res = new TimingResult();
            res.OffsetMs = offsetMs;

            if (absOffset <= perfectWindowMs)
            {
                res.Quality = TimingQuality.Perfect;
                res.PowerFactor = 1.0f;
                res.DeviationDegrees = 0f;
                res.IsEdge = false;
            }
            else if (absOffset <= goodWindowMs)
            {
                res.Quality = TimingQuality.Good;
                res.PowerFactor = 0.85f;
                res.DeviationDegrees = UnityEngine.Random.Range(-4f, 4f);
                res.IsEdge = false;
            }
            else if (offsetMs > goodWindowMs && offsetMs <= maxTimingWindowMs)
            {
                // Early shot: ball hasn't arrived; leading edge risk
                res.Quality = TimingQuality.Early;
                res.PowerFactor = 0.58f;
                res.DeviationDegrees = 22f; // Slices high toward off-side
                res.IsEdge = UnityEngine.Random.value < 0.45f;
            }
            else if (offsetMs < -goodWindowMs && offsetMs >= -maxTimingWindowMs)
            {
                // Late shot: ball has passed bat apex; thick outside edge
                res.Quality = TimingQuality.Late;
                res.PowerFactor = 0.52f;
                res.DeviationDegrees = -35f; // Slices backward toward slips
                res.IsEdge = UnityEngine.Random.value < 0.65f;
            }
            else
            {
                res.Quality = TimingQuality.Missed;
                res.PowerFactor = 0f;
                res.DeviationDegrees = 0f;
                res.IsEdge = false;
            }

            return res;
        }

        private ShotResult ComputeShotPhysics(CricketShot shot, TimingResult timing, BallController ball)
        {
            ShotResult result = new ShotResult();
            result.Shot = shot;
            result.Quality = timing.Quality;
            result.TimingOffsetMs = timing.OffsetMs;
            result.IsEdge = timing.IsEdge;

            if (timing.Quality == TimingQuality.Missed)
            {
                result.ExitVelocity = ball.Velocity; // Ball passes cleanly
                return result;
            }

            // Direction vector on XZ plane based on target shot
            Vector3 targetDirection = GetShotBaseDirection(shot);

            // Apply timing deviation angle
            targetDirection = Quaternion.Euler(0f, timing.DeviationDegrees, 0f) * targetDirection;

            // Elevation angle (Grounded vs Lofted)
            float elevation = selectedElevation == ElevationType.Lofted ? loftedLaunchAngle : groundedLaunchAngle;
            if (timing.IsEdge) elevation = UnityEngine.Random.Range(18f, 35f); // Edges fly aerially

            // Composite 3D exit vector
            Vector3 horizontalDir = new Vector3(targetDirection.x, 0f, targetDirection.z).normalized;
            Vector3 exitDirection = Quaternion.AngleAxis(-elevation, Vector3.Cross(Vector3.up, horizontalDir)) * horizontalDir;

            // Inelastic collision exit speed: v_out = (e * v_in) + (1 + e) * v_bat
            float incomingSpeed = ball.Velocity.magnitude;
            float exitSpeed = (batRestitution * incomingSpeed + (1f + batRestitution) * baseBatSpeedMs) * timing.PowerFactor;

            result.ExitVelocity = exitDirection.normalized * exitSpeed;
            return result;
        }

        private Vector3 GetShotBaseDirection(CricketShot shot)
        {
            Vector3 fwd = transform.forward;
            var bowlerStump = GameObject.Find("Stumps baller side") ?? GameObject.Find("CreaseTarget") ?? GameObject.Find("Bowler");
            if (bowlerStump != null)
            {
                fwd = bowlerStump.transform.position - transform.position;
                fwd.y = 0f;
                if (fwd.sqrMagnitude > 0.01f) fwd.Normalize();
            }

            Vector3 off = Vector3.Cross(Vector3.up, fwd).normalized;
            Vector3 leg = -off;

            switch (shot)
            {
                case CricketShot.StraightDrive:
                    return fwd;

                case CricketShot.CoverDrive:
                    return (fwd + off * 0.85f).normalized;

                case CricketShot.SquareCut:
                    return off;

                case CricketShot.LateCut:
                    return (-fwd * 0.4f + off).normalized;

                case CricketShot.OnDrive:
                    return (fwd + leg * 0.45f).normalized;

                case CricketShot.PullShot:
                    return (fwd * 0.3f + leg).normalized;

                case CricketShot.HookShot:
                    return (-fwd * 0.3f + leg).normalized;

                case CricketShot.LegGlance:
                    return (-fwd * 0.7f + leg * 0.7f).normalized;

                case CricketShot.HelicopterShot:
                    return (fwd + leg * 0.6f).normalized;

                case CricketShot.Dilscoop:
                    return (-fwd + Vector3.up * 0.4f).normalized;

                default:
                    return fwd;
            }
        }

        private void TriggerShotAnimation(CricketShot shot, Footwork foot, ElevationType elev)
        {
            if (batsmanAnimator == null) return;

            batsmanAnimator.SetInteger("Footwork", (int)foot);
            batsmanAnimator.SetInteger("Elevation", (int)elev);
            batsmanAnimator.SetInteger("ShotIndex", (int)shot);
            batsmanAnimator.SetTrigger("PlayShot");
        }

        #endregion
    }
}

