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

        private Vector3 homePosition;
        private Vector3 targetBallIntercept;
        private Vector3 targetStumpsPosition;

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
            targetBallIntercept = interceptPoint;
            targetStumpsPosition = stumpsTarget;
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

