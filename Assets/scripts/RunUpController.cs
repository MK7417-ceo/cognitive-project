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
    public float runSpeed = 2.5f;
    public bool isRunning = false;

    private Vector3 startPosition;
    private Quaternion startRotation;
    public event Action RunUpReachedCrease;

    void Awake()
    {
        startPosition = transform.position;
        startRotation = transform.rotation;
    }

    void Start()
    {
        if (startPosition == Vector3.zero && transform.position != Vector3.zero)
        {
            startPosition = transform.position;
            startRotation = transform.rotation;
        }
    }

    void Update()
    {
        if (isRunning && creaseTarget != null)
        {
            Vector3 fixedTarget = new Vector3(creaseTarget.position.x, transform.position.y, creaseTarget.position.z);
            float distance = Vector3.Distance(transform.position, fixedTarget);

            if (distance > 0.08f)
            {
                // Always face the crease while running in
                Vector3 lookDir = fixedTarget - transform.position;
                lookDir.y = 0f;
                if (lookDir.sqrMagnitude > 0.001f)
                {
                    transform.rotation = Quaternion.LookRotation(lookDir);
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
        transform.position = startPosition;
        transform.rotation = startRotation;

        if (creaseTarget != null && targetDuration > 0.1f)
        {
            Vector3 fixedTarget = new Vector3(creaseTarget.position.x, startPosition.y, creaseTarget.position.z);
            float dist = Vector3.Distance(startPosition, fixedTarget);
            runSpeed = dist / targetDuration;
        }

        isRunning = true;
    }

    public void StopRunUp()
    {
        isRunning = false;
    }
}
