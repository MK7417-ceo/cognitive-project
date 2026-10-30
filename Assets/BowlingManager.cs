using UnityEngine;
using System.Collections;
using System.Collections.Generic;

public enum BowlerType
{
    LeftArmFast,
    RightArmFast,
    LeftArmMediumFast,
    RightArmMediumFast,
    LeftArmOrthodoxSpin,
    LeftArmWristSpin,
    RightArmOffSpin,
    RightArmLegSpin
}

[System.Serializable]
public class BallVariation
{
    public string name;
    public Transform targetPoint;
    public float timeToTarget = 0.6f;
    public float swingMeters = 0f;
    public Vector3 spinTorque = Vector3.zero;
}

public class BowlingManager : MonoBehaviour
{
    [Header("References")]
    public Animator animator;
    public Transform rightHandSpawn;
    public Transform leftHandSpawn;
    public GameObject ballPrefab;

    [Header("UI")]
    public BowlingStyleUI bowlingStyleUI;

    [Header("Over Settings")]
    public int ballsPerOver = 6;

    [Header("Real Bowling Rhythm")]
    [Tooltip("Pause between deliveries: the bowler walks back, then runs in again like a real bowler.")]
    public float betweenBallsDelay = 4f;

    [Header("Bowler Rotation Order")]
    public BowlerType[] bowlerOrder =
    {
        BowlerType.RightArmFast,
        BowlerType.LeftArmFast,
        BowlerType.RightArmOffSpin,
        BowlerType.LeftArmOrthodoxSpin
    };

    [Header("Ball Variations")]
    public List<BallVariation> variations = new List<BallVariation>();

    public BowlerType currentBowler;

    Transform activeSpawn;
    int lastIndex = -1;

    public bool isLeftArm { get; private set; }
    public bool isSpinBowler { get; private set; }

    int ballCount = 0;
    int bowlerIndex = 0;

    // Run-up start, captured before the first ball.
    Vector3 runUpStartPos;
    Quaternion runUpStartRot;
    bool waitingForNextBall = false;
    bool ballReleasedThisDelivery = false;
    Coroutine releaseRoutine;

    void Start()
    {
        if (bowlerOrder == null || bowlerOrder.Length == 0)
        {
            Debug.LogError("BowlingManager: bowlerOrder is empty.");
            return;
        }

        if (ballPrefab == null || ballPrefab.GetComponent<BallThrower>() == null ||
            ballPrefab.GetComponent<Rigidbody>() == null)
        {
            Debug.LogError("BowlingManager: ballPrefab must have BallThrower and Rigidbody on its root.");
            enabled = false;
            return;
        }

        if (variations == null || variations.Count == 0 ||
            variations.Exists(v => v == null || v.targetPoint == null || v.timeToTarget <= 0.01f))
        {
            Debug.LogError("BowlingManager: assign a target point and positive time to every ball variation.");
            enabled = false;
            return;
        }

        runUpStartPos = transform.position;
        runUpStartRot = transform.rotation;

        currentBowler = bowlerOrder[bowlerIndex];
        UpdateBowlingStyleUI();

        StartDelivery();
    }

    void Update()
    {
        // Allow player to manually trigger bowl anytime using SPACEBAR or B
        if (UnityEngine.InputSystem.Keyboard.current != null)
        {
            if (UnityEngine.InputSystem.Keyboard.current.spaceKey.wasPressedThisFrame ||
                UnityEngine.InputSystem.Keyboard.current.bKey.wasPressedThisFrame)
            {
                if (waitingForNextBall)
                {
                    StopAllCoroutines();
                    waitingForNextBall = false;
                }
                if (BallThrower.ActiveMatchBall != null)
                {
                    var stuck = BallThrower.ActiveMatchBall;
                    BallThrower.ReleaseMatchBall(stuck);
                    Destroy(stuck);
                }
                StartDelivery();
            }
        }
    }

    /// <summary>
    /// Exact delivery release timestamp corresponding to each bowler's motion-capture animation.
    /// Fast Bowler: 6.75s, Medium Fast: 4.07s, Spin: 2.37s / 1.68s.
    /// </summary>
    public float GetExpectedReleaseDelay(BowlerType type)
    {
        switch (type)
        {
            case BowlerType.LeftArmFast:
            case BowlerType.RightArmFast:
                return 6.75f;
            case BowlerType.LeftArmMediumFast:
            case BowlerType.RightArmMediumFast:
                return 4.07f;
            case BowlerType.LeftArmOrthodoxSpin:
            case BowlerType.RightArmLegSpin:
                return 2.37f;
            case BowlerType.LeftArmWristSpin:
                return 1.65f;
            case BowlerType.RightArmOffSpin:
                return 1.68f;
            default:
                return 2.5f;
        }
    }

    /// <summary>
    /// Starts a delivery: places bowler at the run-up mark, triggers the mocap running & delivery
    /// animation, and moves him smoothly to the crease in sync with the stride timing.
    /// </summary>
    public void StartDelivery()
    {
        if (CricketMatchManager.Instance != null && CricketMatchManager.Instance.InningsComplete)
            return;

        ballReleasedThisDelivery = false;
        waitingForNextBall = false;

        float releaseDelay = GetExpectedReleaseDelay(currentBowler);

        var runUp = GetComponent<RunUpController>();
        if (runUp != null)
        {
            runUp.BeginRunUp(releaseDelay);
        }
        else
        {
            transform.position = runUpStartPos;
            transform.rotation = runUpStartRot;
        }

        ConfigureBowlerType(true);

        if (releaseRoutine != null) StopCoroutine(releaseRoutine);
        releaseRoutine = StartCoroutine(GuaranteedBallReleaseRoutine(releaseDelay));
    }

    IEnumerator GuaranteedBallReleaseRoutine(float releaseDelay)
    {
        // Add safety window past the exact mocap event timestamp so the animation
        // event has first priority. If it drops or lags, fallback releases cleanly!
        yield return new WaitForSeconds(releaseDelay + 0.25f);
        if (!ballReleasedThisDelivery && !waitingForNextBall)
        {
            OnBallRelease();
        }
    }

    float GetBowlingTypeBlendValue(BowlerType type)
    {
        switch (type)
        {
            case BowlerType.LeftArmFast: return 1f;
            case BowlerType.LeftArmMediumFast: return 2f;
            case BowlerType.LeftArmOrthodoxSpin: return 3f;
            case BowlerType.LeftArmWristSpin: return 4f;
            case BowlerType.RightArmFast: return 5f;
            case BowlerType.RightArmMediumFast: return 6f;
            case BowlerType.RightArmOffSpin: return 7f;
            case BowlerType.RightArmLegSpin: return 8f;
            default: return 5f;
        }
    }

    void ConfigureBowlerType(bool playBowlingAnimation)
    {
        if (CricketMatchManager.Instance != null && CricketMatchManager.Instance.InningsComplete)
            return;

        // LEFT / RIGHT ARM
        isLeftArm =
            currentBowler == BowlerType.LeftArmFast ||
            currentBowler == BowlerType.LeftArmMediumFast ||
            currentBowler == BowlerType.LeftArmOrthodoxSpin ||
            currentBowler == BowlerType.LeftArmWristSpin;

        // SPIN / FAST
        isSpinBowler =
            currentBowler == BowlerType.LeftArmOrthodoxSpin ||
            currentBowler == BowlerType.LeftArmWristSpin ||
            currentBowler == BowlerType.RightArmOffSpin ||
            currentBowler == BowlerType.RightArmLegSpin;

        // HAND SPAWN
        activeSpawn = isLeftArm ? leftHandSpawn : rightHandSpawn;

        if (animator != null)
        {
            animator.SetFloat("BowlingType", GetBowlingTypeBlendValue(currentBowler));
        }

        // ONLY ONE ANIMATOR TRIGGER
        if (playBowlingAnimation && animator != null)
        {
            animator.ResetTrigger("Bowl");
            animator.SetTrigger("Bowl");
        }
    }

    BallVariation PickVariation()
    {
        if (variations.Count == 0) return null;

        int idx = Random.Range(0, variations.Count);
        if (idx == lastIndex && variations.Count > 1)
            idx = (idx + 1) % variations.Count;

        lastIndex = idx;
        return variations[idx];
    }

    // ANIMATION EVENT (Also called by GuaranteedBallReleaseRoutine)
    public void OnBallRelease()
    {
        if (ballReleasedThisDelivery) return;
        ballReleasedThisDelivery = true;

        if (releaseRoutine != null)
        {
            StopCoroutine(releaseRoutine);
            releaseRoutine = null;
        }

        // A delivery animation may already be playing when the innings ends.
        if (CricketMatchManager.Instance != null && CricketMatchManager.Instance.InningsComplete)
            return;

        var runUp = GetComponent<RunUpController>();
        if (runUp != null)
        {
            runUp.StopRunUp();
        }

        if (waitingForNextBall) return;

        // Force-clear any dead or stale ball so bowler is never stuck.
        if (BallThrower.ActiveMatchBall != null)
        {
            var oldBall = BallThrower.ActiveMatchBall;
            var oldPhysics = oldBall.GetComponent<BallHitPhysics>();
            if (oldPhysics != null && (oldPhysics.State == BallHitPhysics.BallState.Dead || !oldBall.activeInHierarchy))
            {
                BallThrower.ReleaseMatchBall(oldBall);
                Destroy(oldBall);
            }
            else
            {
                StartCoroutine(NextBallRoutine());
                return;
            }
        }

        if (ballPrefab == null)
        {
            Debug.LogError("BowlingManager: ballPrefab is not assigned.");
            return;
        }

        if (activeSpawn == null)
        {
            Debug.LogError("BowlingManager: activeSpawn is not set.");
            return;
        }

        BallVariation v = PickVariation();
        if (v == null || v.targetPoint == null || v.timeToTarget <= 0.01f)
        {
            Debug.LogError("BowlingManager: selected ball variation is incomplete.");
            return;
        }

        float finalSwing = isLeftArm ? -v.swingMeters : v.swingMeters;

        GameObject ball = Instantiate(
            ballPrefab,
            activeSpawn.position,
            activeSpawn.rotation
        );

        // Tag the ball with its delivery type so pitch physics can react
        // differently for fast / spin / googly / bouncer / yorker, left vs right arm.
        var flight = ball.AddComponent<BallFlightData>();
        flight.isLeftArm = isLeftArm;
        flight.variationName = v.name;
        flight.spinKind = ClassifySpin(currentBowler, v.name);
        flight.deliveryDirection = (v.targetPoint.position - activeSpawn.position).normalized;

        BallHitPhysics ballPhysics = ball.GetComponent<BallHitPhysics>();
        if (ballPhysics == null)
            ballPhysics = ball.AddComponent<BallHitPhysics>();
        ballPhysics.DeliveringBowler = this;

        BallThrower ballThrower = ball.GetComponent<BallThrower>();
        if (ballThrower == null)
        {
            Debug.LogError("BowlingManager: BallThrower component is missing on the ball prefab.");
            Destroy(ball);
            return;
        }

        ballThrower.Launch(
            activeSpawn.position,
            v.targetPoint.position,
            v.timeToTarget,
            finalSwing,
            v.spinTorque
        );

        OnBallDelivered();
    }

    // Classify the delivery for pitch behaviour. Mirroring (left vs right arm)
    // is applied by BallHitPhysics using flight.isLeftArm.
    BallFlightData.SpinKind ClassifySpin(BowlerType bowler, string variationName)
    {
        string n = (variationName ?? "").ToLowerInvariant();
        if (n.Contains("googly")) return BallFlightData.SpinKind.Googly;
        if (n.Contains("bouncer")) return BallFlightData.SpinKind.Bouncer;
        if (n.Contains("yorker")) return BallFlightData.SpinKind.Yorker;

        switch (bowler)
        {
            case BowlerType.RightArmOffSpin: return BallFlightData.SpinKind.OffSpin;
            case BowlerType.RightArmLegSpin: return BallFlightData.SpinKind.LegSpin;
            case BowlerType.LeftArmOrthodoxSpin: return BallFlightData.SpinKind.OffSpin;
            case BowlerType.LeftArmWristSpin: return BallFlightData.SpinKind.LegSpin;
            default: return BallFlightData.SpinKind.Fast;
        }
    }

    void OnBallDelivered()
    {
        // Real rhythm: pause, walk back to the run-up start, THEN bowl again.
        if (!waitingForNextBall)
            StartCoroutine(NextBallRoutine());
    }

    /// <summary>Count a legal delivery, not a wide/no-ball attempt.</summary>
    public void RecordLegalBall()
    {
        ballCount++;
        if (ballCount < Mathf.Max(1, ballsPerOver)) return;

        ballCount = 0;
        if (bowlerOrder != null && bowlerOrder.Length > 0)
        {
            bowlerIndex = (bowlerIndex + 1) % bowlerOrder.Length;
            currentBowler = bowlerOrder[bowlerIndex];
            UpdateBowlingStyleUI();
        }
    }

    /// <summary>Reset this bowler's over state and begin a fresh innings run-up.</summary>
    public void BeginNewInnings()
    {
        if (bowlerOrder == null || bowlerOrder.Length == 0) return;

        ballCount = 0;
        bowlerIndex = 0;
        currentBowler = bowlerOrder[bowlerIndex];
        waitingForNextBall = false;
        UpdateBowlingStyleUI();
        StartDelivery();
    }

    IEnumerator NextBallRoutine()
    {
        waitingForNextBall = true;

        yield return new WaitForSeconds(betweenBallsDelay);

        // Do NOT bowl the next delivery while the current ball is still live.
        // Safety timeout (3.5 s) so a dead/stuck ball never freezes the match.
        float waited = 0f;
        while (waited < 3.5f)
        {
            if (BallThrower.ActiveMatchBall == null) break;
            yield return new WaitForSeconds(0.25f);
            waited += 0.25f;
        }

        // Force cleanup any remaining ball so bowler never freezes
        if (BallThrower.ActiveMatchBall != null)
        {
            var stuck = BallThrower.ActiveMatchBall;
            BallThrower.ReleaseMatchBall(stuck);
            Destroy(stuck);
        }

        bool inningsComplete = CricketMatchManager.Instance != null &&
            CricketMatchManager.Instance.InningsComplete;
        if (!inningsComplete)
        {
            StartDelivery();
        }
        else
        {
            waitingForNextBall = false;
        }
    }

    void UpdateBowlingStyleUI()
    {
        if (bowlingStyleUI == null) return;

        string text = GetBowlerDisplayName(currentBowler);
        Color color = isSpinBowler ? Color.cyan : Color.yellow;

        bowlingStyleUI.Show(text, color);
    }

    string GetBowlerDisplayName(BowlerType type)
    {
        switch (type)
        {
            case BowlerType.RightArmFast: return "RIGHT ARM FAST BOWLER";
            case BowlerType.LeftArmFast: return "LEFT ARM FAST BOWLER";
            case BowlerType.RightArmMediumFast: return "RIGHT ARM MEDIUM FAST";
            case BowlerType.LeftArmMediumFast: return "LEFT ARM MEDIUM FAST";
            case BowlerType.RightArmOffSpin: return "RIGHT ARM OFF SPIN";
            case BowlerType.RightArmLegSpin: return "RIGHT ARM LEG SPIN";
            case BowlerType.LeftArmOrthodoxSpin: return "LEFT ARM ORTHODOX SPIN";
            case BowlerType.LeftArmWristSpin: return "LEFT ARM WRIST SPIN";
        }
        return "";
    }
}
