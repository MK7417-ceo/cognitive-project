using UnityEngine;
using System;

/// <summary>
/// Moves the bowler smoothly from the run-up start to the crease.
/// Runs in sync with the bowler's motion-capture running animation,
/// arriving at the crease at the exact ball-release frame.
/// </summary>
public class RunUpController : MonoBehaviour
{
    [Header("Run-up Settings")]
    public Transform creaseTarget;
    public float runSpeed = 3.2f;
    public bool isRunning = false;

    private Vector3 startPosition;
    private Quaternion startRotation;
    public event Action RunUpReachedCrease;

    void Awake()
    {
        EnsureCreaseTarget();
        CaptureStartPosition();
    }

    void Start()
    {
        EnsureCreaseTarget();
        if (startPosition == Vector3.zero || (creaseTarget != null && Vector3.Distance(startPosition, creaseTarget.position) < 2.0f))
        {
            CaptureStartPosition();
        }
    }

    private void EnsureCreaseTarget()
    {
        if (creaseTarget == null)
        {
            var go = GameObject.Find("CreaseTarget") ?? GameObject.Find("Stumps baller side");
            if (go != null) creaseTarget = go.transform;
        }
    }

    private void CaptureStartPosition()
    {
        startPosition = transform.position;
        startRotation = transform.rotation;

        if (creaseTarget != null && Vector3.Distance(startPosition, creaseTarget.position) < 2.0f)
        {
            // Bowler was positioned directly at crease; establish authentic ~11m run-up origin
            Vector3 offset = new Vector3(11.5f, 0f, 0f);
            startPosition = creaseTarget.position + offset;
            transform.position = startPosition;
        }
    }

    void Update()
    {
        if (isRunning && creaseTarget != null)
        {
            Vector3 fixedTarget = new Vector3(creaseTarget.position.x, transform.position.y, creaseTarget.position.z);
            float distance = Vector3.Distance(transform.position, fixedTarget);

            if (distance > 0.12f)
            {
                // Always face the crease while running in
                Vector3 lookDir = fixedTarget - transform.position;
                lookDir.y = 0f;
                if (lookDir.sqrMagnitude > 0.001f)
                {
                    transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(lookDir), 15f * Time.deltaTime);
                }

                transform.position = Vector3.MoveTowards(transform.position, fixedTarget, runSpeed * Time.deltaTime);
            }
            else
            {
                isRunning = false;
                RunUpReachedCrease?.Invoke();
            }
        }
    }

    /// <summary>
    /// Teleport back to run-up mark and begin running to the crease, timed to arrive
    /// precisely when the delivery animation reaches ball release.
    /// </summary>
    public void BeginRunUp(float targetDuration = 0f)
    {
        EnsureCreaseTarget();
        if (startPosition == Vector3.zero || (creaseTarget != null && Vector3.Distance(startPosition, creaseTarget.position) < 2.0f))
        {
            CaptureStartPosition();
        }

        transform.position = startPosition;
        transform.rotation = startRotation;

        if (creaseTarget != null && targetDuration > 0.1f)
        {
            Vector3 fixedTarget = new Vector3(creaseTarget.position.x, startPosition.y, creaseTarget.position.z);
            float dist = Vector3.Distance(startPosition, fixedTarget);
            runSpeed = Mathf.Clamp(dist / targetDuration, 2.5f, 6.0f);
        }
        else
        {
            runSpeed = 3.2f;
        }

        isRunning = true;
    }

    public void StopRunUp()
    {
        isRunning = false;
    }
}
