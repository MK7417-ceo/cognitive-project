using System;
using System.Collections.Generic;
using UnityEngine;

namespace WCC2.Core
{
    public struct HawkEyeVerdict
    {
        public bool PitchingInLine;
        public bool ImpactInLine;
        public bool WicketsHitting;
        public bool IsOut;
        public string SummaryText;
    }

    public class DRSHawkEyeSystem : MonoBehaviour
    {
        public static DRSHawkEyeSystem Instance { get; private set; }

        [Header("Stump Dimensions & Zone")]
        [SerializeField] private Transform strikerStumps;
        [SerializeField] private float stumpWidthMeters = 0.2286f; // 9 inches
        [SerializeField] private float stumpHeightMeters = 0.7112f; // 28 inches
        [SerializeField] private LineRenderer hawkEyeLineRenderer;

        private readonly List<Vector3> recordedTrajectory = new List<Vector3>(120);
        private Vector3 recordedPitchPoint;
        private Vector3 recordedPadImpactPoint;

        public event Action<HawkEyeVerdict> OnReviewConcluded;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        public void StartRecordingTrajectory()
        {
            recordedTrajectory.Clear();
            if (hawkEyeLineRenderer != null)
            {
                hawkEyeLineRenderer.positionCount = 0;
                hawkEyeLineRenderer.enabled = false;
            }
        }

        public void RecordPoint(Vector3 point)
        {
            recordedTrajectory.Add(point);
        }

        public void RecordPitchPoint(Vector3 pitchPoint)
        {
            recordedPitchPoint = pitchPoint;
        }

        public void RecordPadImpact(Vector3 padPoint)
        {
            recordedPadImpactPoint = padPoint;
        }

        /// <summary>
        /// Runs Hawk-Eye parabolic extrapolation and evaluates MCC Law 36 (LBW).
        /// </summary>
        public HawkEyeVerdict EvaluateLBWReview(Vector3 postPadVelocity)
        {
            Vector3 stumpsPos = strikerStumps != null ? strikerStumps.position : Vector3.zero;

            // 1. Pitching Check (Cannot be pitched outside leg stump)
            float pitchOffset = Mathf.Abs(recordedPitchPoint.x - stumpsPos.x);
            bool pitchingInLine = pitchOffset <= (stumpWidthMeters * 0.5f + 0.05f);

            // 2. Impact Check (Impact in line with stumps)
            float impactOffset = Mathf.Abs(recordedPadImpactPoint.x - stumpsPos.x);
            bool impactInLine = impactOffset <= (stumpWidthMeters * 0.5f + 0.08f);

            // 3. Project trajectory to stumps line (Z = stumpsPos.z)
            float distZ = Mathf.Abs(stumpsPos.z - recordedPadImpactPoint.z);
            float timeToStumps = Mathf.Max(0.05f, distZ / Mathf.Max(1.0f, Mathf.Abs(postPadVelocity.z)));

            float projectedX = recordedPadImpactPoint.x + postPadVelocity.x * timeToStumps;
            float projectedY = recordedPadImpactPoint.y + postPadVelocity.y * timeToStumps + 0.5f * Physics.gravity.y * timeToStumps * timeToStumps;

            bool hittingX = Mathf.Abs(projectedX - stumpsPos.x) <= (stumpWidthMeters * 0.5f);
            bool hittingY = projectedY >= 0.02f && projectedY <= stumpHeightMeters;
            bool wicketsHitting = hittingX && hittingY;

            bool isOut = pitchingInLine && impactInLine && wicketsHitting;

            HawkEyeVerdict verdict = new HawkEyeVerdict
            {
                PitchingInLine = pitchingInLine,
                ImpactInLine = impactInLine,
                WicketsHitting = wicketsHitting,
                IsOut = isOut,
                SummaryText = isOut ? "DECISION: OUT (DRS CONFIRMED)" : "DECISION: NOT OUT"
            };

            DrawHawkEyeProjection(recordedPadImpactPoint, new Vector3(projectedX, projectedY, stumpsPos.z));

            OnReviewConcluded?.Invoke(verdict);
            Debug.Log($"[Hawk-Eye DRS] {verdict.SummaryText} | Pitching: {pitchingInLine}, Impact: {impactInLine}, Wickets: {wicketsHitting}");

            return verdict;
        }

        private void DrawHawkEyeProjection(Vector3 start, Vector3 end)
        {
            if (hawkEyeLineRenderer == null) return;

            hawkEyeLineRenderer.enabled = true;
            hawkEyeLineRenderer.positionCount = 20;

            for (int i = 0; i < 20; i++)
            {
                float t = i / 19f;
                Vector3 p = Vector3.Lerp(start, end, t);
                p.y += Mathf.Sin(t * Mathf.PI) * 0.25f; // Parabolic loft
                hawkEyeLineRenderer.SetPosition(i, p);
            }
        }
    }
}

