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

    /// <summary>
    /// The bowler delivers from the BOWLER's-end crease, 20.12 m from the
    /// striker's stumps (MCC Law 6). The scene's "CreaseTarget" object
    /// sits at the BATSMAN end (1.68 m from the striker's stumps) — the
    /// old code pointed the run-up at it, so the bowler ran across the
    /// whole pitch, through the stumps and toward the batsman/non-striker.
    /// Resolve the delivery point from the pitch geometry instead: the
    /// bowler's-end crease on the stump line, with the bowler's body
    /// offset sideways so he passes BESIDE the stumps, never through them.
    /// Also used as the run-up start (11.5 m behind the crease).
    /// Assumption (user's "runner up"): this is the bowler's run-up
    /// approach; no separate "runner" object exists in the project.
    /// </summary>
    public float pitchLengthMeters = 20.12f; // MCC Law 6: 22 yards

    /// <summary>Minimum sideways clearance between the bowler's body and the stump line, in metres.</summary>
    public float stumpClearanceMeters = 0.45f;

    /// <summary>Minimum clearance of the whole run-up path from any player/stumps, in metres.</summary>
    public float pathClearanceMeters = 0.6f;

    bool runUpGeometryResolved;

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

    /// <summary>
    /// Resolve the bowler's-end delivery point and run-up start from the
    /// pitch geometry. Safe to call repeatedly; only recomputes once the
    /// striker's stumps are known (they are built in
    /// CricketMatchManager.Start, i.e. after this Awake).
    /// </summary>
    public void ResolveRunUpGeometry()
    {
        Vector3 strikerStumps = Vector3.zero;
        var match = CricketMatchManager.Instance;
        if (match != null && match.Stumps != null)
            strikerStumps = match.Stumps.transform.position;
        if (strikerStumps == Vector3.zero)
        {
            var st = GameObject.Find("StumpTarget") ?? GameObject.Find("stumps batsman side");
            if (st != null) strikerStumps = st.transform.position;
        }
        if (strikerStumps == Vector3.zero) return;

        // Pitch direction: stumps -> bowler (the direction of play).
        Vector3 pitchDir = transform.position - strikerStumps;
        pitchDir.y = 0f;
        if (pitchDir.sqrMagnitude < 0.01f)
        {
            var bowlerGo = GameObject.Find("Bowler");
            if (bowlerGo != null) pitchDir = bowlerGo.transform.position - strikerStumps;
            pitchDir.y = 0f;
        }
        if (pitchDir.sqrMagnitude < 0.01f) pitchDir = Vector3.forward;
        pitchDir.Normalize();

        float pitchLength = pitchLengthMeters;
        if (MCCLawsManager.Instance != null && MCCLawsManager.Instance.pitchLength > 1f)
            pitchLength = MCCLawsManager.Instance.pitchLength;

        // Bowler's-end crease on the stump line, 20.12 m from the striker.
        Vector3 bowlerEnd = strikerStumps + pitchDir * pitchLength;
        bowlerEnd.y = 0f;

        // Sideways axis across the pitch; keep the bowler's body beside
        // the stumps (never on the stump line) so he cannot run through them.
        Vector3 lateral = Vector3.Cross(Vector3.up, pitchDir).normalized;
        float sideOffset = Vector3.Dot(transform.position - bowlerEnd, lateral);
        if (Mathf.Abs(sideOffset) < stumpClearanceMeters)
            sideOffset = sideOffset < 0f ? -stumpClearanceMeters : stumpClearanceMeters;

        Vector3 deliveryPoint = bowlerEnd + lateral * sideOffset;
        deliveryPoint.y = 0f;

        // Run-up start: 11.5 m straight back down the pitch from the
        // delivery point, on the same lateral line (no diagonal crossing).
        Vector3 runUpStart = deliveryPoint - pitchDir * 11.5f;
        runUpStart.y = 0f;

        // Path-clearance guard: the straight run-up line must stay clear
        // of the striker, the non-striker and the striker's stumps. Shift
        // the whole line sideways until it does (it normally already does:
        // the delivery point is a full pitch away from the batsman).
        Vector3 guardShift = Vector3.zero;
        foreach (Vector3 keepOut in KeepOutPoints(strikerStumps))
        {
            float clearance = DistancePointToSegment(keepOut, runUpStart, deliveryPoint);
            if (clearance < pathClearanceMeters)
            {
                float push = pathClearanceMeters - clearance + 0.1f;
                Vector3 away = keepOut - ClosestPointOnSegment(keepOut, runUpStart, deliveryPoint);
                away.y = 0f;
                if (away.sqrMagnitude < 0.001f) away = lateral;
                guardShift += away.normalized * push;
            }
        }
        if (guardShift.sqrMagnitude > 0.001f)
        {
            // Shift sideways only, never along the pitch.
            guardShift = lateral * Vector3.Dot(guardShift, lateral);
            runUpStart += guardShift;
            deliveryPoint += guardShift;
            Debug.LogWarning($"RunUpController: run-up path shifted sideways by {guardShift.magnitude:F2} m to stay clear of players/stumps.");
        }

        // Reuse one runtime target object for the delivery point.
        var targetGo = GameObject.Find("BowlerCreaseTarget");
        if (targetGo == null)
        {
            targetGo = new GameObject("BowlerCreaseTarget");
            Debug.Log($"RunUpController: bowler's-end crease target created at {deliveryPoint} (pitch {pitchLength:F2} m, side offset {sideOffset:F2} m).");
        }
        targetGo.transform.position = deliveryPoint;
        creaseTarget = targetGo.transform;

        startPosition = runUpStart;
        startRotation = Quaternion.LookRotation(pitchDir, Vector3.up);
        runUpGeometryResolved = true;
    }

    Vector3[] KeepOutPoints(Vector3 strikerStumps)
    {
        var points = new System.Collections.Generic.List<Vector3>();
        points.Add(strikerStumps);
        // Striker (VR player / scene batsman) and non-striker.
        var xrGo = GameObject.Find("XR Origin (VR)");
        if (xrGo != null) points.Add(xrGo.transform.position);
        foreach (var pm in FindObjectsByType<PlayerMovement>(FindObjectsInactive.Include))
        {
            if (pm != null) points.Add(pm.transform.position);
        }
        return points.ToArray();
    }

    static float DistancePointToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        return Vector3.Distance(p, ClosestPointOnSegment(p, a, b));
    }

    static Vector3 ClosestPointOnSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float t = ab.sqrMagnitude > 0.0001f
            ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude)
            : 0f;
        return a + ab * t;
    }

    private void EnsureCreaseTarget()
    {
        // Prefer the pitch-geometry target; only fall back to the scene's
        // "CreaseTarget" when the stumps cannot be found at all (and warn,
        // because that object is at the batsman end).
        ResolveRunUpGeometry();
        if (runUpGeometryResolved) return;

        if (creaseTarget == null)
        {
            var go = GameObject.Find("CreaseTarget") ?? GameObject.Find("Stumps baller side");
            if (go != null)
            {
                creaseTarget = go.transform;
                Debug.LogWarning("RunUpController: striker's stumps not found; run-up target is the scene CreaseTarget (UNVERIFIED — check it is the bowler's end, not the batsman end).");
            }
        }
    }

    private void CaptureStartPosition()
    {
        // Prefer the pitch-geometry run-up start (11.5 m behind the
        // bowler's-end crease, beside the stumps). Only use the scene
        // position when the geometry cannot be resolved yet.
        ResolveRunUpGeometry();
        if (runUpGeometryResolved) return;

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
        // Re-resolve now: the striker's stumps (built in
        // CricketMatchManager.Start) only exist by the first delivery.
        ResolveRunUpGeometry();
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
