using System.Collections.Generic;
using UnityEngine;

/// <summary>Places nine humanoid fielders and assigns each nearby ball to one fielder.</summary>
public class FieldingManager : MonoBehaviour
{
    float ReactRange => CricketMatchManager.Instance != null
        ? CricketMatchManager.Instance.boundaryRadius
        : 70f;
    readonly List<DynamicFielder> fielders = new List<DynamicFielder>(9);
    DynamicFielder chasingFielder;
    BallHitPhysics trackedBall;
    Vector3 mainWicketPosition;
    WCC2.Core.FieldManager wcc2FieldManager;

    public static FieldingManager Build(Vector3 bowlerPosition, Vector3 wicketPosition, BowlingManager humanTemplate)
    {
        var existing = FindAnyObjectByType<FieldingManager>();
        if (existing != null) return existing;

        Vector3 pitchDirection = wicketPosition - bowlerPosition;
        pitchDirection.y = 0f;
        if (pitchDirection.sqrMagnitude < 0.01f) pitchDirection = Vector3.forward;
        pitchDirection.Normalize();
        Vector3 offSide = Vector3.Cross(Vector3.up, pitchDirection).normalized;
        Vector3 pitchMiddle = (bowlerPosition + wicketPosition) * 0.5f;

        var root = new GameObject("NineHumanFielders");
        var manager = root.AddComponent<FieldingManager>();
        manager.mainWicketPosition = wicketPosition;

        // Attacking limited-overs field for a right-handed batsman.
        // Frame: pitchDirection points bowler -> striker's stumps and on
        // behind the batsman, so +pitchDirection is BEHIND the batsman and
        // -pitchDirection is TOWARD the bowler. offSide =
        // Cross(up, pitchDirection) is the off side for a right-handed
        // batsman (his left); -offSide is the leg side. Every offset below
        // is measured from the striker's stumps, so the field is correct
        // whatever the scene pitch length is. Distances are the real ones:
        // slips 4-6 m, gully ~8 m, point 28 m, cover 25 m, mid-off/on
        // 25 m, square leg 20 m, fine leg 25 m. Six fielders off side,
        // three leg side — spread around the ground, not bunched on one.
        Vector3[] positions =
        {
            wicketPosition + pitchDirection * 3.0f + offSide * 2.5f,   // 1st slip (~3.9 m, off side, behind)
            wicketPosition + pitchDirection * 4.0f + offSide * 4.5f,   // 2nd slip (~6.0 m, off side, behind)
            wicketPosition + pitchDirection * 2.0f + offSide * 8.0f,   // gully (~8.2 m, off side, behind square)
            wicketPosition - pitchDirection * 3.0f + offSide * 27.8f,  // point (28 m, off side, square)
            wicketPosition - pitchDirection * 12.0f + offSide * 22.0f, // cover (25 m, off side, in front)
            wicketPosition - pitchDirection * 22.0f + offSide * 12.0f, // mid-off (25 m, off side, straighter)
            wicketPosition - pitchDirection * 22.0f - offSide * 12.0f, // mid-on (25 m, leg side, straighter)
            wicketPosition + pitchDirection * 2.0f - offSide * 20.0f,  // square leg (20 m, leg side, square)
            wicketPosition + pitchDirection * 15.0f - offSide * 20.0f  // fine leg (25 m, leg side, behind)
        };

        string[] names =
        {
            "Fielder_Slip_1", "Fielder_Slip_2", "Fielder_Gully", "Fielder_Cover",
            "Fielder_Point", "Fielder_MidOff", "Fielder_MidOn", "Fielder_SquareLeg", "Fielder_FineLeg"
        };

        for (int i = 0; i < positions.Length; i++)
        {
            positions[i].y = 0f;
            Vector3 towardPitch = pitchMiddle - positions[i];
            towardPitch.y = 0f;
            Quaternion rotation = towardPitch.sqrMagnitude > 0.01f
                ? Quaternion.LookRotation(towardPitch.normalized, Vector3.up)
                : Quaternion.identity;

            GameObject human = HumanCricketActor.Create(humanTemplate, names[i], positions[i], rotation);
            if (human == null) continue;

            human.transform.SetParent(root.transform, true);
            var fielder = human.AddComponent<DynamicFielder>();
            fielder.Initialize(positions[i]);
            manager.fielders.Add(fielder);
        }

        Debug.Log("FieldingManager: created " + manager.fielders.Count + " human fielders — attacking field: 6 off side (2 slips, gully, point, cover, mid-off), 3 leg side (mid-on, square leg, fine leg).");
        return manager;
    }

    void Update()
    {
        // Fielders only ever chase a ball AFTER the bat has hit it.
        // A bowled delivery still Flying to the batsman is nobody's ball:
        // assigning the closest fielder to it sends a fielder running up
        // the pitch toward the bowler on every delivery.
        if (trackedBall == null || trackedBall.State == BallHitPhysics.BallState.Dead)
        {
            ClearAssignment();
            trackedBall = FindLiveBall();
            if (trackedBall == null || trackedBall.State != BallHitPhysics.BallState.Hit) return;
        }

        // Item 13: two fielding systems run in the same match (this legacy
        // one and the WCC2 FieldManager). If the WCC2 side has already sent
        // its nearest fielder after this ball, yield: exactly ONE fielder
        // in the whole match may chase a ball, and the other eight stay put.
        // If the WCC2 side never dispatches (e.g. its fieldManager is
        // missing), this manager owns the chase as before.
        if (wcc2FieldManager == null)
            wcc2FieldManager = FindAnyObjectByType<WCC2.Core.FieldManager>();
        if (wcc2FieldManager != null && wcc2FieldManager.HasActiveChase)
        {
            ClearChasingFielder();
            return;
        }

        // Keep the slips clear around the wicket so the wicketkeeper owns
        // catches immediately behind the batter.
        if (Vector3.Distance(trackedBall.transform.position, mainWicketPosition) <= 5f)
        {
            ClearChasingFielder();
            return;
        }

        if (chasingFielder != null && !chasingFielder.IsAvailable)
            return;

        ClearChasingFielder();

        // Pick the fielder nearest the ball's PREDICTED path, not its
        // current spot: a hit ball crosses the field in under a second, so
        // the fielder closest to where it is NOW is often one it has
        // already passed.
        Vector3 ballPosition = trackedBall.transform.position;
        Rigidbody ballBody = trackedBall.GetComponent<Rigidbody>();
        Vector3 ballVelocity = ballBody != null ? ballBody.linearVelocity : Vector3.zero;
        Vector3 predicted = ballPosition + ballVelocity * 0.4f;
        predicted.y = 0f;

        DynamicFielder closest = null;
        float closestDistance = ReactRange;
        foreach (DynamicFielder fielder in fielders)
        {
            if (fielder == null || !fielder.IsAvailable || fielder.IsChasing) continue;

            float distance = Vector3.Distance(fielder.transform.position, predicted);
            if (distance < closestDistance)
            {
                closestDistance = distance;
                closest = fielder;
            }
        }

        if (closest != null)
        {
            chasingFielder = closest;
            chasingFielder.AssignBall(trackedBall);
            Debug.Log($"FieldingManager: nearest fielder {closest.gameObject.name} chasing the ball; all other fielders hold their positions.");
        }
    }

    /// <summary>
    /// Calls off any chase and sends every fielder back to his home
    /// fielding position. Called when a new delivery is about to start, so
    /// no stale chaser from the previous ball is still running.
    /// </summary>
    public void RecallAll()
    {
        ClearAssignment();
    }

    void ClearAssignment()
    {
        ClearChasingFielder();
        trackedBall = null;
    }

    void ClearChasingFielder()
    {
        if (chasingFielder != null) chasingFielder.ClearBall();
        chasingFielder = null;
    }

    static BallHitPhysics FindLiveBall()
    {
        // Prefer the match registry: old caught/resolved balls can remain in
        // the scene briefly while their cleanup timer runs.
        // Hit balls only: a Flying delivery belongs to the batsman and the
        // keeper (after it passes the stumps), never to a fielder.
        GameObject activeBall = BallThrower.ActiveMatchBall;
        BallHitPhysics activePhysics = activeBall != null
            ? activeBall.GetComponent<BallHitPhysics>()
            : null;
        // Item 13: fielders chase only a HIT ball. Before this fix any live
        // ball qualified — including the bowled delivery still Flying to the
        // batsman — so a fielder could be sent after the delivery before the
        // batsman had even played it. The wicketkeeper owns Flying balls.
        if (activePhysics != null && activePhysics.State == BallHitPhysics.BallState.Hit)
            return activePhysics;

        foreach (BallHitPhysics candidate in FindObjectsByType<BallHitPhysics>(FindObjectsInactive.Exclude))
            if (candidate != null && candidate.State == BallHitPhysics.BallState.Hit)
                return candidate;
        return null;
    }
}
