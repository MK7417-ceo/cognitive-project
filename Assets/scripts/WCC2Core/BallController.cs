using System;
using UnityEngine;

namespace WCC2.Core
{
    public enum DeliveryCategory
    {
        FastOutswing,
        FastInswing,
        FastReverseSwing,
        FastYorker,
        FastBouncer,
        OffSpin,
        LegSpin,
        Googly,
        TopSpinner
    }

    public enum BallPhase
    {
        InHand,
        FlightToPitch,
        PostPitchFlight,
        HitInPlay,
        Fielded,
        Dead
    }

    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(SphereCollider))]
    public class BallController : MonoBehaviour
    {
        [Header("Ball Physical Specifications")]
        [Tooltip("Standard cricket ball mass in kilograms (~156-163 grams).")]
        [SerializeField] private float ballMass = 0.160f;
        [Tooltip("Ball radius in meters (standard diameter ~7.2cm).")]
        [SerializeField] private float ballRadius = 0.036f;
        [Tooltip("Air density at sea level in kg/m^3.")]
        [SerializeField] private float airDensity = 1.225f;
        [Tooltip("Aerodynamic drag coefficient for a stitched leather ball.")]
        [SerializeField] private float dragCoefficient = 0.31f;
        [Tooltip("Magnus aerodynamic lift/drift scaling factor.")]
        [SerializeField] private float magnusCoefficient = 0.00045f;

        [Header("Pitch Turf Interaction")]
        [Range(0.3f, 0.75f)]
        [Tooltip("Normal coefficient of restitution (vertical bounce dampening).")]
        [SerializeField] private float pitchRestitution = 0.54f;
        [Range(0.15f, 0.6f)]
        [Tooltip("Tangential turf friction (controls turn bite and pace retention).")]
        [SerializeField] private float pitchFriction = 0.38f;
        [Range(0f, 6f)]
        [Tooltip("Degrees of maximum random seam deviation on hitting the turf seam.")]
        [SerializeField] private float maxSeamDeviationDegrees = 3.2f;

        [Header("Visual Landing Marker Prefab")]
        [Tooltip("Optional ground marker GameObject projected at the predicted pitch landing point.")]
        [SerializeField] private GameObject landingMarkerPrefab;

        // Runtime Components & State
        private Rigidbody rb;
        private SphereCollider ballCollider;
        private GameObject activeLandingMarker;

        public BallPhase Phase { get; private set; } = BallPhase.InHand;
        public DeliveryCategory CurrentDelivery { get; private set; }
        public Vector3 Velocity => rb != null ? rb.linearVelocity : Vector3.zero;
        public Vector3 SpinTorque { get; private set; }
        public Vector3 PredictedLandingPoint { get; private set; }
        public float DeliverySpeedKmh { get; private set; }

        // Delivery Events
        public event Action<Vector3> OnBallPitched;
        public event Action<Vector3, float> OnBallHitByBat;
        public event Action OnBallDead;
        public event Action<Collision> OnStumpsHit;

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();
            ballCollider = GetComponent<SphereCollider>();

            rb.mass = ballMass;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.useGravity = true;

            ballCollider.radius = ballRadius;
        }

        private void FixedUpdate()
        {
            if (Phase == BallPhase.FlightToPitch || Phase == BallPhase.PostPitchFlight)
            {
                ApplyAerodynamicForces();
            }
        }

        /// <summary>
        /// Launches the ball toward the batsman with parabolic kinematic velocity, aerodynamic swing, and spin.
        /// </summary>
        public void LaunchDelivery(
            Vector3 releasePoint,
            Vector3 targetPitchPoint,
            float targetSpeedKmh,
            DeliveryCategory category)
        {
            transform.position = releasePoint;
            CurrentDelivery = category;
            DeliverySpeedKmh = targetSpeedKmh;

            float speedMs = targetSpeedKmh / 3.6f;
            Vector3 displacement = targetPitchPoint - releasePoint;
            Vector3 horizontalDisp = new Vector3(displacement.x, 0f, displacement.z);
            float horizontalDist = horizontalDisp.magnitude;

            // Travel time to landing point based on speed
            float timeToLanding = Mathf.Max(0.2f, horizontalDist / speedMs);

            // Kinematic parabolic velocity calculation (v = d/t - 0.5*g*t)
            float vx = horizontalDisp.x / timeToLanding;
            float vz = horizontalDisp.z / timeToLanding;
            float vy = (displacement.y - 0.5f * Physics.gravity.y * (timeToLanding * timeToLanding)) / timeToLanding;

            Vector3 launchVelocity = new Vector3(vx, vy, vz);

            // Compute Spin Torque based on category
            SpinTorque = CalculateSpinTorque(category, launchVelocity);

            // Reset and launch
            rb.linearVelocity = launchVelocity;
            rb.angularVelocity = SpinTorque;
            Phase = BallPhase.FlightToPitch;

            // Spawn or update Dynamic Landing Marker on turf
            PredictedLandingPoint = targetPitchPoint;
            CreateOrUpdateLandingMarker(targetPitchPoint, targetSpeedKmh);
        }

        /// <summary>
        /// Computes in-flight Aerodynamic Drag and Magnus Effect (in-air swing / drift).
        /// </summary>
        private void ApplyAerodynamicForces()
        {
            Vector3 v = rb.linearVelocity;
            float speed = v.magnitude;
            if (speed < 0.5f) return;

            // 1. Aerodynamic Drag: F_d = -0.5 * C_d * rho * A * |v| * v
            float crossSectionArea = Mathf.PI * ballRadius * ballRadius;
            Vector3 dragForce = -0.5f * dragCoefficient * airDensity * crossSectionArea * speed * v;
            rb.AddForce(dragForce, ForceMode.Force);

            // 2. Magnus Effect: F_m = S_0 * (omega x v)
            Vector3 magnusForce = magnusCoefficient * Vector3.Cross(rb.angularVelocity, v);
            rb.AddForce(magnusForce, ForceMode.Force);
        }

        private Vector3 CalculateSpinTorque(DeliveryCategory category, Vector3 forwardDir)
        {
            Vector3 normFwd = forwardDir.normalized;
            Vector3 lateral = Vector3.Cross(Vector3.up, normFwd).normalized;

            switch (category)
            {
                case DeliveryCategory.FastOutswing:
                    // Seam tilted toward slips (~20 deg), backspin stabilizes seam
                    return normFwd * 45f + lateral * 180f + Vector3.up * 35f;

                case DeliveryCategory.FastInswing:
                    // Seam tilted toward fine leg
                    return -normFwd * 45f + lateral * 180f - Vector3.up * 35f;

                case DeliveryCategory.FastReverseSwing:
                    // High-speed boundary-layer differential
                    return -normFwd * 90f + lateral * 220f - Vector3.up * 80f;

                case DeliveryCategory.OffSpin:
                    // Index finger rotation: side spin + top spin
                    return Vector3.up * 220f + lateral * 90f;

                case DeliveryCategory.LegSpin:
                    // Wrist spin: anti-clockwise rotation
                    return -Vector3.up * 250f + lateral * 70f;

                case DeliveryCategory.Googly:
                    // Back-of-the-hand: turns in like off-spin
                    return Vector3.up * 230f - lateral * 60f;

                case DeliveryCategory.TopSpinner:
                    // Forward tumble: dips sharply in the air and kicks high off pitch
                    return lateral * 260f;

                default:
                    // Normal fast delivery (upright seam backspin)
                    return lateral * 160f;
            }
        }

        private void OnCollisionEnter(Collision collision)
        {
            // 1. Turf / Pitch Collision
            if (Phase == BallPhase.FlightToPitch && collision.gameObject.CompareTag("Pitch"))
            {
                ContactPoint contact = collision.GetContact(0);
                HandlePitchImpact(contact);
                return;
            }

            // 2. Wicket / Stumps Collision
            if (collision.gameObject.name.ToLowerInvariant().Contains("stump") ||
                collision.gameObject.name.ToLowerInvariant().Contains("bail"))
            {
                OnStumpsHit?.Invoke(collision);
            }
        }

        private void HandlePitchImpact(ContactPoint contact)
        {
            Phase = BallPhase.PostPitchFlight;

            // Remove landing marker upon pitching
            if (activeLandingMarker != null)
            {
                Destroy(activeLandingMarker);
                activeLandingMarker = null;
            }

            Vector3 inVelocity = rb.linearVelocity;
            Vector3 normal = contact.normal;

            // Decompose velocity into normal (vertical) and tangential (horizontal)
            float vNormal = Vector3.Dot(inVelocity, normal);
            Vector3 vTangential = inVelocity - vNormal * normal;

            // Restitution bounce (dampened vertical kick)
            float outVNormal = -vNormal * pitchRestitution;

            // Tangential friction and Spin Transfer
            Vector3 spinSurfaceVel = Vector3.Cross(rb.angularVelocity, normal * ballRadius);
            Vector3 outVTangential = vTangential * (1f - pitchFriction) + spinSurfaceVel * pitchFriction;

            // Seam Deviation Randomizer (Fast deliveries hitting upright seam)
            if (CurrentDelivery == DeliveryCategory.FastOutswing ||
                CurrentDelivery == DeliveryCategory.FastInswing ||
                CurrentDelivery == DeliveryCategory.FastYorker)
            {
                float devAngle = UnityEngine.Random.Range(-maxSeamDeviationDegrees, maxSeamDeviationDegrees);
                outVTangential = Quaternion.AngleAxis(devAngle, normal) * outVTangential;
            }

            rb.linearVelocity = outVTangential + normal * outVNormal;

            OnBallPitched?.Invoke(contact.point);
        }

        /// <summary>
        /// Called when the bat contacts the ball, passing the calculated dynamic exit impulse.
        /// </summary>
        public void ApplyBatImpulse(Vector3 exitVelocity, float powerMultiplier)
        {
            Phase = BallPhase.HitInPlay;
            rb.linearVelocity = exitVelocity * powerMultiplier;

            // Apply spin to the hit ball based on elevation and slice
            Vector3 hitSpin = Vector3.Cross(Vector3.up, exitVelocity.normalized) * 80f;
            rb.angularVelocity = hitSpin;

            OnBallHitByBat?.Invoke(transform.position, rb.linearVelocity.magnitude * 3.6f);
        }

        public void MarkDead()
        {
            Phase = BallPhase.Dead;
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            OnBallDead?.Invoke();
        }

        private void CreateOrUpdateLandingMarker(Vector3 pitchPoint, float speedKmh)
        {
            if (landingMarkerPrefab == null) return;

            if (activeLandingMarker == null)
            {
                activeLandingMarker = Instantiate(landingMarkerPrefab, pitchPoint, Quaternion.identity);
            }
            else
            {
                activeLandingMarker.transform.position = pitchPoint;
            }

            // Color-code marker based on speed (Red: 140+ km/h, Yellow: 120-140 km/h, Green/Cyan: Spin)
            var renderer = activeLandingMarker.GetComponentInChildren<Renderer>();
            if (renderer != null)
            {
                Color markerColor = speedKmh >= 138f ? Color.red : (speedKmh >= 115f ? Color.yellow : Color.cyan);
                renderer.material.color = markerColor;
            }
        }

        private void OnDestroy()
        {
            if (activeLandingMarker != null)
            {
                Destroy(activeLandingMarker);
            }
        }
    }
}

