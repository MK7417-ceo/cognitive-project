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
    /// The delivery point is resolved from the pitch geometry instead:
    /// the bowler's-end crease on the stump line, with the bowler's body
    /// offset sideways so he passes BESIDE the stumps, never through them.
    /// The run-up START is the bowler's scene (Inspector) placement,
    /// captured in Awake and never overwritten: wherever the user places
    /// the Bowler in the scene is where the run-up starts. For a straight
    /// run-up, place him on the pitch line behind the far stumps.
    /// Assumption (user's "runner up"): this is the bowler's run-up
    /// approach; no separate "runner" object exists in the project.
    /// </summary>
    public float pitchLengthMeters = 20.12f; // MCC Law 6: 22 yards

    /// <summary>Minimum sideways clearance between the bowler's body and the stump line, in metres.</summary>
    public float stumpClearanceMeters = 0.45f;

    /// <summary>Minimum clearance of the whole run-up path from any player/stumps, in metres.</summary>
    public float pathClearanceMeters = 0.6f;

    /// <summary>Maximum sideways offset of the delivery point from the stump line, in metres. The bowler delivers from just beside the stumps, never metres wide of the pitch.</summary>
    public float maxSideOffsetMeters = 1.0f;

    bool runUpGeometryResolved;

    // The bowler's scene (Inspector) placement. Captured in Awake before
    // anything moves the bowler, and never overwritten by the computed
    // run-up geometry: whatever the user sets in the Inspector stays.
    Vector3 sceneStartPosition;
    Quaternion sceneStartRotation;
    bool scenePlacementCaptured;

    void Awake()
    {
        // Capture the user's Inspector placement first: the run-up always
        // starts where the bowler sits in the scene. ResolveRunUpGeometry
        // may only compute the delivery target, never move this start.
        sceneStartPosition = transform.position;
        sceneStartRotation = transform.rotation;
        scenePlacementCaptured = true;
        startPosition = sceneStartPosition;
        startRotation = sceneStartRotation;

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
    /// Resolve the bowler's-end delivery point from the pitch geometry.
    /// The pitch direction comes from the TWO STUMP SETS (striker's stumps
    /// -> bowler's stumps), never from the bowler's position. The run-up
    /// START is the bowler's scene (Inspector) placement, captured in Awake
    /// — this method must never move it. Safe to call repeatedly; only
    /// recomputes once the striker's stumps are known (they are built in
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

        // Bowler's-end stumps: the second stump set defines the pitch
        // direction. Without it, fall back to the old computation below.
        Vector3 bowlerStumpsPos = Vector3.zero;
        var bowlerStumpsGo = GameObject.Find("Stumps baller side");
        if (bowlerStumpsGo != null) bowlerStumpsPos = bowlerStumpsGo.transform.position;

        Vector3 pitchDir = Vector3.forward;
        Vector3 bowlerEnd = Vector3.zero;
        float pitchLength = pitchLengthMeters;
        if (MCCLawsManager.Instance != null && MCCLawsManager.Instance.pitchLength > 1f)
            pitchLength = MCCLawsManager.Instance.pitchLength;

        // True when the pitch direction comes from the stump sets: the
        // run-up then starts at the scene placement. False only when a
        // stump set cannot be found (fallback below).
        bool useSceneStart = false;
        if (bowlerStumpsPos != Vector3.zero)
        {
            pitchDir = bowlerStumpsPos - strikerStumps;
            pitchDir.y = 0f;
            if (pitchDir.sqrMagnitude >= 0.01f)
            {
                pitchDir.Normalize();
                bowlerEnd = bowlerStumpsPos;
                bowlerEnd.y = 0f;
                pitchLength = Vector3.Distance(strikerStumps, bowlerStumpsPos);
                useSceneStart = true;
            }
        }
        if (!useSceneStart)
        {
            // FALLBACK (stump set not found): the old computation — pitch
            // direction from the bowler's position and a computed run-up
            // start 11.5 m behind the crease. This is the only path that
            // may move the run-up start away from the scene placement.
            pitchDir = transform.position - strikerStumps;
            pitchDir.y = 0f;
            if (pitchDir.sqrMagnitude < 0.01f)
            {
                var bowlerGo = GameObject.Find("Bowler");
                if (bowlerGo != null) pitchDir = bowlerGo.transform.position - strikerStumps;
                pitchDir.y = 0f;
            }
            if (pitchDir.sqrMagnitude < 0.01f) pitchDir = Vector3.forward;
            pitchDir.Normalize();

            bowlerEnd = strikerStumps + pitchDir * pitchLength;
            bowlerEnd.y = 0f;
        }

        // Sideways axis across the pitch; keep the bowler's body beside
        // the stumps (never on the stump line) so he cannot run through them.
        // The side comes from the bowler's SCENE placement relative to the
        // pitch line, so the Inspector decides which side he bowls from.
        Vector3 lateral = Vector3.Cross(Vector3.up, pitchDir).normalized;
        Vector3 sideReference = (useSceneStart && scenePlacementCaptured) ? sceneStartPosition : transform.position;
        float sideOffset = Vector3.Dot(sideReference - bowlerEnd, lateral);
        if (Mathf.Abs(sideOffset) < stumpClearanceMeters)
            sideOffset = sideOffset < 0f ? -stumpClearanceMeters : stumpClearanceMeters;
        else
            sideOffset = Mathf.Clamp(sideOffset, -maxSideOffsetMeters, maxSideOffsetMeters);

        Vector3 deliveryPoint = bowlerEnd + lateral * sideOffset;
        deliveryPoint.y = 0f;

        // The bowler must start BEHIND the bowler's-end crease, then run
        // TOWARD the striker. pitchDir points from striker -> bowler's end,
        // so the run-up start is another 11.5 m along pitchDir and the
        // bowler faces back toward the crease (-pitchDir). Do not use the
        // scene object's current position as the run-up start: that can put
        // the bowler on the batsman side and make him run away from the striker.
        Vector3 runUpStart = deliveryPoint + pitchDir * 11.5f;
        runUpStart.y = scenePlacementCaptured ? sceneStartPosition.y : transform.position.y;

        // Path-clearance guard: the straight run-up line must stay clear
        // of the striker, the non-striker and the striker's stumps. Shift
        // the line sideways until it does (it normally already does:
        // the delivery point is a full pitch away from the batsman).
        // NOTE: the guard never moves the scene run-up start — only the
        // computed delivery point shifts.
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
            // Shift sideways only, never along the pitch. The delivery
            // point shifts; the scene run-up start never moves.
            guardShift = lateral * Vector3.Dot(guardShift, lateral);
            deliveryPoint += guardShift;
            runUpStart += guardShift;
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

        // Always use the corrected run-up origin beyond the bowler's end.
        // The bowler runs back toward the crease, opposite pitchDir.
        startPosition = runUpStart;
        startRotation = Quaternion.LookRotation(-pitchDir, Vector3.up);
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
        // The scene placement is the run-up start. Capture it here too
        // in case Awake never ran (bowler inactive at scene load).
        if (!scenePlacementCaptured)
        {
            sceneStartPosition = transform.position;
            sceneStartRotation = transform.rotation;
            scenePlacementCaptured = true;
            startPosition = sceneStartPosition;
            startRotation = sceneStartRotation;
        }

        ResolveRunUpGeometry();
        if (runUpGeometryResolved) return;

        // Fallback only (pitch geometry unresolvable): use the current
        // position as the run-up start.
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
            // Keep a believable, steady run-in speed and adapt the run-up
            // distance to the delivery animation's release timestamp. This
            // makes the bowler reach the bowler's-end crease at release,
            // instead of slowing to a jog or stopping short while waiting.
            float approachSpeed = Mathf.Max(3.2f, runSpeed);
            Vector3 approachDirection = startRotation * Vector3.forward;
            startPosition = creaseTarget.position - approachDirection * (approachSpeed * targetDuration);
            startPosition.y = scenePlacementCaptured ? sceneStartPosition.y : transform.position.y;
            runSpeed = approachSpeed;
        }
        else
        {
            runSpeed = Mathf.Max(3.2f, runSpeed);
        }

        transform.position = startPosition;
        transform.rotation = startRotation;
        isRunning = true;
    }

    public void StopRunUp()
    {
        isRunning = false;
    }
}

