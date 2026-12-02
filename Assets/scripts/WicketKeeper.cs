using UnityEngine;

/// <summary>Humanoid wicketkeeper that tracks, moves for, and gathers the ball.</summary>
public class WicketKeeper : MonoBehaviour
{
    const float CatchRadius = 1.25f;
    const float TrackRange = 3.5f;
    const float TrackSpeed = 7.5f;
    const float ReactRange = 16f;

    Transform gloveAnchor;
    Vector3 homePos;
    // The stump line the keeper must never cross toward the bowler.
    // stumpPos = striker's stumps; awayFromBowler points from the bowler
    // past the stumps, i.e. to the keeper's side of the line.
    Vector3 stumpPos;
    Vector3 awayFromBowler;
    bool stumpLineSet;
    BallHitPhysics heldBall;
    float holdTimer;

    public static WicketKeeper Build(Vector3 stumpPos, Vector3 awayFromBowler, BowlingManager humanTemplate)
    {
        var existing = FindAnyObjectByType<WicketKeeper>();
        if (existing != null) return existing;

        Vector3 pos = stumpPos + awayFromBowler * 1.7f;
        pos.y = 0f;
        Quaternion facingBowler = Quaternion.LookRotation(-awayFromBowler, Vector3.up);
        GameObject root = HumanCricketActor.Create(humanTemplate, "HumanWicketKeeper", pos, facingBowler);
        if (root == null) return null;

        var keeper = root.AddComponent<WicketKeeper>();
        keeper.homePos = pos;
        keeper.stumpPos = stumpPos;
        keeper.awayFromBowler = awayFromBowler.normalized;
        keeper.stumpLineSet = keeper.awayFromBowler.sqrMagnitude > 0.01f;
        keeper.Construct();
        Debug.Log($"WicketKeeper: human keeper positioned at {pos}");
        return keeper;
    }

    public static WicketKeeper Build(Vector3 stumpPos, Vector3 awayFromBowler)
    {
        return Build(stumpPos, awayFromBowler,
            FindAnyObjectByType<BowlingManager>(FindObjectsInactive.Include));
    }

    void Construct()
    {
        gloveAnchor = new GameObject("KeeperGloveTarget").transform;
        gloveAnchor.SetParent(transform, false);
        gloveAnchor.localPosition = new Vector3(0f, 1.0f, 0.38f);
    }

    void Update()
    {
        if (heldBall != null)
        {
            holdTimer -= Time.deltaTime;
            if (holdTimer <= 0f && heldBall != null)
            {
                Destroy(heldBall.gameObject);
                heldBall = null;
            }
            return;
        }

        BallHitPhysics ball = FindLiveBall();
        // A bowled delivery still Flying to the batsman is NOT the keeper's
        // ball yet: he may only gather it AFTER it has passed the stumps
        // (or the batsman). Before that he waits at home behind the stumps
        // instead of walking up the pitch onto the delivery line and
        // catching the ball in front of the bowler. A Hit ball (edge/shot)
        // is live for him anywhere, as before.
        bool liveBall = ball != null &&
            (ball.State == BallHitPhysics.BallState.Hit ||
             (ball.State == BallHitPhysics.BallState.Flying && HasBallPassedStumps(ball.transform.position)));

        Vector3 target = homePos;
        float speed = 2f;

        if (liveBall)
        {
            Vector3 ballPos = ball.transform.position;
            Vector3 toBall = ballPos - homePos;
            toBall.y = 0f;

            if (toBall.magnitude <= ReactRange)
            {
                target = homePos + Vector3.ClampMagnitude(toBall, TrackRange);
                speed = TrackSpeed;

                Vector3 look = ballPos - transform.position;
                look.y = 0f;
                if (look.sqrMagnitude > 0.04f)
                    transform.rotation = Quaternion.Slerp(transform.rotation,
                        Quaternion.LookRotation(look, Vector3.up), 10f * Time.deltaTime);
            }

            // Catch check, every frame: the fastest exit speed is 42 m/s,
            // so the ball moves at most ~0.7 m per 60 fps frame -- less than
            // CatchRadius (1.25 m) -- so the ball is always seen inside the
            // catch sphere on at least one frame before it can pass the
            // keeper. HumanCricketActor disables every keeper collider, so
            // no body capsule can deflect the ball before this check fires.
            if (Vector3.Distance(gloveAnchor.position, ballPos) <= CatchRadius)
            {
                Catch(ball);
                return;
            }
        }

        // The keeper's feet never cross the stump line toward the bowler:
        // even while tracking a Hit ball he stays on his side of the line.
        if (stumpLineSet)
        {
            float alongLine = Vector3.Dot(target - stumpPos, awayFromBowler);
            if (alongLine < 0f) target -= awayFromBowler * alongLine;
        }

        target.y = 0f;
        transform.position = Vector3.MoveTowards(transform.position, target, speed * Time.deltaTime);
    }

    /// <summary>True once the ball is on the keeper's side of the stump line.</summary>
    bool HasBallPassedStumps(Vector3 ballPos)
    {
        if (!stumpLineSet) return true;
        return Vector3.Dot(ballPos - stumpPos, awayFromBowler) > 0f;
    }

    void Catch(BallHitPhysics ball)
    {
        // Never steal a delivery that has not passed the stumps yet,
        // even if some other path calls Catch() directly.
        if (ball.State == BallHitPhysics.BallState.Flying && !HasBallPassedStumps(ball.transform.position))
            return;

        // Capture BEFORE MarkCaught(): it sets the ball Dead, after which
        // WouldBeCaughtOut can no longer be read. A Flying delivery the
        // keeper gathers untouched is a dot ball (Law 33), not a dismissal.
        bool caughtOut = ball.WouldBeCaughtOut;
        bool runOut = ball.MarkCaught();
        ball.transform.SetParent(gloveAnchor, true);
        heldBall = ball;
        holdTimer = 1.5f;

        if (CricketMatchManager.Instance != null)
        {
            if (runOut)
                CricketMatchManager.Instance.ShowMessage("RUN OUT BY THE KEEPER!", Color.cyan);
            else if (caughtOut)
                // Law 33: bat-hit ball held before touching the ground.
                CricketMatchManager.Instance.ShowMessage("OUT — CAUGHT BY THE KEEPER!", Color.cyan);
            else
                // Training feedback only: an untouched delivery gathered by
                // the keeper is a dot ball. Never show "CAUGHT" for it.
                CricketMatchManager.Instance.ShowMessage("DOT BALL", Color.white, 1.0f);
        }
        Debug.Log($"WicketKeeper: gathered the ball. caughtOut={caughtOut} runOut={runOut}");
    }

    static BallHitPhysics FindLiveBall()
    {
        GameObject activeBall = BallThrower.ActiveMatchBall;
        BallHitPhysics activePhysics = activeBall != null
            ? activeBall.GetComponent<BallHitPhysics>()
            : null;
        if (activePhysics != null && activePhysics.State != BallHitPhysics.BallState.Dead)
            return activePhysics;

        foreach (BallHitPhysics candidate in FindObjectsByType<BallHitPhysics>(FindObjectsInactive.Exclude))
        {
            if (candidate != null &&
                candidate.State != BallHitPhysics.BallState.Dead &&
                candidate.gameObject.activeInHierarchy)
                return candidate;
        }
        return null;
    }
}
