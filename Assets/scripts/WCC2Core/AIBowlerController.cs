using System;
using System.Collections;
using UnityEngine;

namespace WCC2.Core
{
    public enum BowlerStyle
    {
        RightArmFast,
        LeftArmFast,
        RightArmOffSpin,
        RightArmLegSpin
    }

    public class AIBowlerController : MonoBehaviour
    {
        [Header("Bowler Specifications")]
        [SerializeField] private BowlerStyle style = BowlerStyle.RightArmFast;
        [SerializeField] private float topSpeedKmh = 145f;
        [SerializeField] private float slowerSpeedKmh = 118f;
        [Range(0f, 0.5f)]
        [Tooltip("Scatter dispersion radius simulating bowler skill/accuracy.")]
        [SerializeField] private float controlAccuracyRadius = 0.18f;

        [Header("Scene References")]
        [SerializeField] private BallController ballInstance;
        [SerializeField] private Transform handReleaseTransform;
        [SerializeField] private Transform batsmanStumps;
        [SerializeField] private Animator bowlerAnimator;

        public event Action OnDeliveryInitiated;

        public void InitiateDelivery()
        {
            StartCoroutine(DeliverySequenceRoutine());
        }

        private IEnumerator DeliverySequenceRoutine()
        {
            OnDeliveryInitiated?.Invoke();

            // 1. If BowlingManager is attached on this bowler, coordinate directly with it
            var bm = GetComponent<BowlingManager>();
            if (bm != null)
            {
                bm.StartDelivery();
                yield break;
            }

            // 2. Standalone AIBowler delivery
            DeliveryCategory chosenCategory = SelectStrategicDelivery();
            Vector3 targetPitchPoint = ComputeTargetPitchPoint(chosenCategory);
            float targetSpeed = SelectDeliveryPace(chosenCategory);

            float strideDelay = (style == BowlerStyle.RightArmFast || style == BowlerStyle.LeftArmFast) ? 2.5f : 1.8f;

            var runUp = GetComponent<RunUpController>();
            if (runUp != null)
            {
                runUp.BeginRunUp(strideDelay);
            }

            // Play bowling run-up and delivery animation
            if (bowlerAnimator != null)
            {
                bowlerAnimator.ResetTrigger("Bowl");
                bowlerAnimator.SetTrigger("Bowl");
            }

            yield return new WaitForSeconds(strideDelay);

            // 3. Launch ball with calculated physics
            if (ballInstance == null)
            {
                var existing = BallThrower.ActiveMatchBall;
                if (existing != null) ballInstance = existing.GetComponent<BallController>();
                if (ballInstance == null)
                {
                    var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    sphere.name = "WCC2_MatchBall";
                    sphere.transform.localScale = Vector3.one * 0.12f;
                    ballInstance = sphere.AddComponent<BallController>();
                }
            }

            if (ballInstance != null)
            {
                Vector3 releasePos = handReleaseTransform != null ? handReleaseTransform.position : transform.position + Vector3.up * 2.1f;
                ballInstance.LaunchDelivery(releasePos, targetPitchPoint, targetSpeed, chosenCategory);
            }
        }

        private DeliveryCategory SelectStrategicDelivery()
        {
            float roll = UnityEngine.Random.value;

            switch (style)
            {
                case BowlerStyle.RightArmFast:
                case BowlerStyle.LeftArmFast:
                    if (roll < 0.40f) return DeliveryCategory.FastOutswing;
                    if (roll < 0.70f) return DeliveryCategory.FastInswing;
                    if (roll < 0.88f) return DeliveryCategory.FastYorker;
                    return DeliveryCategory.FastBouncer;

                case BowlerStyle.RightArmOffSpin:
                    if (roll < 0.65f) return DeliveryCategory.OffSpin;
                    if (roll < 0.85f) return DeliveryCategory.TopSpinner;
                    return DeliveryCategory.FastYorker;

                case BowlerStyle.RightArmLegSpin:
                default:
                    if (roll < 0.60f) return DeliveryCategory.LegSpin;
                    if (roll < 0.85f) return DeliveryCategory.Googly;
                    return DeliveryCategory.TopSpinner;
            }
        }

        private Vector3 ComputeTargetPitchPoint(DeliveryCategory category)
        {
            Vector3 stumpsPos = batsmanStumps != null ? batsmanStumps.position : new Vector3(0f, 0f, 0f);

            // Distance along the pitch axis (Z) from stumps
            float pitchLengthOffsetZ;

            switch (category)
            {
                case DeliveryCategory.FastYorker:
                    pitchLengthOffsetZ = 1.2f; // Very full (blockhole)
                    break;
                case DeliveryCategory.FastBouncer:
                    pitchLengthOffsetZ = 8.5f; // Short pitch
                    break;
                case DeliveryCategory.TopSpinner:
                case DeliveryCategory.LegSpin:
                case DeliveryCategory.OffSpin:
                    pitchLengthOffsetZ = 3.8f; // Spin good length (gives maximum turn angle)
                    break;
                default:
                    pitchLengthOffsetZ = 4.8f; // Standard good length
                    break;
            }

            // Lateral line offset (off-stump corridor vs leg-side)
            float lateralLineX = UnityEngine.Random.Range(-0.25f, 0.45f);

            Vector3 idealPitchPoint = stumpsPos + new Vector3(lateralLineX, 0f, pitchLengthOffsetZ);

            // Add bowler skill scatter
            Vector2 randomScatter = UnityEngine.Random.insideUnitCircle * controlAccuracyRadius;
            idealPitchPoint += new Vector3(randomScatter.x, 0f, randomScatter.y);
            idealPitchPoint.y = 0f;

            return idealPitchPoint;
        }

        private float SelectDeliveryPace(DeliveryCategory category)
        {
            if (category == DeliveryCategory.FastYorker)
                return topSpeedKmh;

            if (category == DeliveryCategory.OffSpin || category == DeliveryCategory.LegSpin || category == DeliveryCategory.Googly)
                return UnityEngine.Random.Range(84f, 96f);

            // Slower ball chance for fast bowlers
            if (UnityEngine.Random.value < 0.20f)
                return slowerSpeedKmh;

            return UnityEngine.Random.Range(topSpeedKmh - 6f, topSpeedKmh);
        }
    }
}

