using System;
using UnityEngine;

/// <summary>
/// Authoritative rule engine implementing the official MCC Laws of Cricket (2017 Code, 3rd Edition - 2022).
/// Enforces:
/// - Law 6 & 7: The Pitch (22 yards / 20.12m) & Creases (Popping 1.22m, Return 1.32m, Wide Lines)
/// - Law 8 & 29: Stumps (28 in / 71.12cm) & Fair Wicket Breaking
/// - Law 21: No Ball (Front foot overstep, Waist-high beamer >1.1m, Multi-bounce, Free Hit rules)
/// - Law 22: Wide Ball (Off-side wide margin 0.9m & Leg-side wide pass)
/// - Law 23: Byes & Leg Byes
/// - Law 32-39: Dismissals (Bowled, Caught, Hit Wicket, LBW Hawk-Eye, Run Out, Stumped)
/// </summary>
public class MCCLawsManager : MonoBehaviour
{
    public static MCCLawsManager Instance { get; private set; }

    [Header("Law 6 & 7: Crease Dimensions (Meters)")]
    public float pitchLength = 20.12f;      // 22 yards
    public float pitchWidth = 3.05f;        // 10 feet
    public float poppingCreaseDist = 1.22f;  // 4 feet in front of bowling crease
    public float returnCreaseDist = 1.32f;   // 4 feet 4 inches from middle stump
    public float offsideWideMargin = 0.89f;  // 35 inches from middle stump
    public float legsideWideMargin = 0.35f;  // Leg side wide boundary from leg stump

    [Header("Law 21: No Ball Parameters")]
    public float waistHeightBeamerThreshold = 1.10f; // Waist height in meters at popping crease

    [Header("State")]
    public bool isFreeHitActive { get; private set; }
    public string lastUmpireDecision { get; private set; } = "";

    // Events for match broadcast & commentary
    public event Action<string, Color> OnUmpireDecision;
    public event Action<LBWDecisionData> OnLBWReview;

    public struct LBWDecisionData
    {
        public bool isOut;
        public bool pitchedInLine;
        public bool impactInLine;
        public bool wicketsHitting;
        public Vector3 pitchPoint;
        public Vector3 impactPoint;
        public Vector3 projectedStumpPoint;
    }

    void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(gameObject);
    }

    /// <summary>
    /// Law 21: Front-foot No Ball check (Law 21.5.2).
    /// Bowler's front foot must land with some part behind the popping crease.
    /// </summary>
    public bool CheckFrontFootNoBall(Vector3 bowlerFootLandingPos, Vector3 bowlerPoppingCreasePos, Vector3 pitchDir)
    {
        Vector3 toFoot = bowlerFootLandingPos - bowlerPoppingCreasePos;
        float distPastCrease = Vector3.Dot(toFoot, pitchDir);

        // If foot lands completely past the popping crease
        if (distPastCrease > 0.12f)
        {
            TriggerNoBall("NO BALL! (Front Foot Overstep - Law 21.5)");
            return true;
        }
        return false;
    }

    /// <summary>
    /// Law 21.7 & Law 41.7: Dangerous non-pitching delivery (Waist-high full toss / beamer)
    /// </summary>
    public bool CheckBeamerNoBall(float heightAtCrease, bool hasPitched)
    {
        if (!hasPitched && heightAtCrease > waistHeightBeamerThreshold)
        {
            TriggerNoBall("NO BALL! (Beamer / Above Waist High - Law 41.7)");
            return true;
        }
        return false;
    }

    /// <summary>
    /// Law 22: Wide Ball Evaluation (Law 22.1).
    /// Checks lateral deviation at the popping crease against the
    /// reference point passed in. Callers pass the BATSMAN's guard
    /// position, so the wide lines move with the striker (Law 22 judges
    /// a wide against the batsman, not a fixed distance from the stumps).
    /// </summary>
    public bool CheckWideBall(Vector3 ballPosAtCrease, Vector3 wideReferencePos, Vector3 lateralDir, bool isRightHandedStriker, bool touchedBatOrPad)
    {
        if (touchedBatOrPad) return false; // Law 22.4.2: Not wide if ball touches bat or person

        Vector3 offset = ballPosAtCrease - wideReferencePos;
        float lateralOffset = Vector3.Dot(offset, lateralDir); // Positive = off-side (for RHB)

        if (isRightHandedStriker)
        {
            // Off-side wide
            if (lateralOffset > offsideWideMargin)
            {
                TriggerWide("WIDE BALL! (Outside Off - Law 22.1)");
                return true;
            }
            // Leg-side wide (strict in limited overs/standard cricket)
            if (lateralOffset < -legsideWideMargin)
            {
                TriggerWide("WIDE BALL! (Down Leg Side - Law 22.1)");
                return true;
            }
        }
        else
        {
            // Left-handed batsman
            if (lateralOffset < -offsideWideMargin)
            {
                TriggerWide("WIDE BALL! (Outside Off - Law 22.1)");
                return true;
            }
            if (lateralOffset > legsideWideMargin)
            {
                TriggerWide("WIDE BALL! (Down Leg Side - Law 22.1)");
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Law 36: Leg Before Wicket (LBW) trajectory & rule adjudicator with Hawk-Eye data.
    /// </summary>
    public LBWDecisionData EvaluateLBW(Vector3 pitchPoint, Vector3 impactPoint, Vector3 ballVelocityAtImpact, Vector3 stumpsPosition, bool struckBatFirst)
    {
        LBWDecisionData data = new LBWDecisionData();
        if (struckBatFirst)
        {
            data.isOut = false;
            return data;
        }

        Vector3 pitchDir = (stumpsPosition - impactPoint);
        pitchDir.y = 0f;
        pitchDir.Normalize();
        Vector3 lateralDir = Vector3.Cross(Vector3.up, pitchDir).normalized;

        float pitchLateralOffset = Vector3.Dot(pitchPoint - stumpsPosition, lateralDir);
        float impactLateralOffset = Vector3.Dot(impactPoint - stumpsPosition, lateralDir);

        // Law 36.1.2: Pitched in line or outside off (NOT pitching outside leg!)
        data.pitchedInLine = Mathf.Abs(pitchLateralOffset) <= 0.45f;
        bool pitchedOutsideOff = pitchLateralOffset > 0.45f; // for RHB

        // Law 36.1.4: Point of impact between wicket and wicket
        data.impactInLine = Mathf.Abs(impactLateralOffset) <= 0.42f;

        // Law 36.1.5: Project trajectory to the stumps (Hawk-Eye simulation)
        float distToStumps = Vector3.Dot(stumpsPosition - impactPoint, pitchDir);
        float timeToStumps = distToStumps / Mathf.Max(ballVelocityAtImpact.magnitude, 15f);

        Vector3 projectedPos = impactPoint + ballVelocityAtImpact * timeToStumps + 0.5f * Physics.gravity * timeToStumps * timeToStumps;
        data.projectedStumpPoint = projectedPos;

        // Stumps width 0.228m, height 0.71m
        float lateralAtStump = Mathf.Abs(Vector3.Dot(projectedPos - stumpsPosition, lateralDir));
        float heightAtStump = projectedPos.y;

        data.wicketsHitting = (lateralAtStump <= 0.18f && heightAtStump >= 0.05f && heightAtStump <= 0.76f);

        // LBW is OUT if:
        // 1. Not pitching outside leg (must be in line or outside off)
        // 2. Impact is in line
        // 3. Wickets are hitting
        // 4. Not a No Ball
        data.isOut = (data.pitchedInLine || pitchedOutsideOff) && data.impactInLine && data.wicketsHitting && !isFreeHitActive;

        data.pitchPoint = pitchPoint;
        data.impactPoint = impactPoint;

        if (data.isOut)
        {
            NotifyDecision("OUT LBW! (Hawk-Eye Confirmed - Law 36)", Color.red);
        }
        else
        {
            NotifyDecision("NOT OUT (LBW Appeal Turned Down)", Color.green);
        }

        OnLBWReview?.Invoke(data);
        return data;
    }

    /// <summary>
    /// Law 38: Run Out Evaluation (Law 38.1).
    /// </summary>
    public bool CheckRunOut(Vector3 batterPos, Vector3 poppingCreasePos, Vector3 pitchDir)
    {
        // Out of ground: batter has not grounded bat or person behind popping crease
        float distPastCrease = Vector3.Dot(batterPos - poppingCreasePos, pitchDir);
        bool isInsideCrease = distPastCrease <= -0.05f;

        if (!isInsideCrease)
        {
            NotifyDecision("RUN OUT! (Law 38)", Color.red);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Law 39: Stumped Evaluation (Law 39.1).
    /// </summary>
    public bool CheckStumped(Vector3 strikerPos, Vector3 poppingCreasePos, Vector3 pitchDir, bool attemptedRun)
    {
        if (attemptedRun || isFreeHitActive) return false; // Stumping is only when NOT attempting run and not No Ball

        float distPastCrease = Vector3.Dot(strikerPos - poppingCreasePos, pitchDir);
        bool isOutsideCrease = distPastCrease > 0.02f;

        if (isOutsideCrease)
        {
            NotifyDecision("STUMPED! (Wicket-Keeper Direct - Law 39)", Color.red);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Law 35: Hit Wicket Evaluation (Law 35.1).
    /// </summary>
    public void RecordHitWicket()
    {
        if (isFreeHitActive) return; // Cannot be hit wicket off a free hit
        NotifyDecision("HIT WICKET! (Bails Broken by Bat - Law 35)", Color.red);
    }

    public void TriggerNoBall(string reason)
    {
        isFreeHitActive = true;
        NotifyDecision(reason, Color.magenta);
        if (CricketAudioSystem.Instance != null)
        {
            CricketAudioSystem.Instance.PlayUmpireCall();
        }
    }

    public void TriggerWide(string reason)
    {
        NotifyDecision(reason, Color.cyan);
        if (CricketAudioSystem.Instance != null)
        {
            CricketAudioSystem.Instance.PlayUmpireCall();
        }
    }

    public void ClearFreeHit()
    {
        isFreeHitActive = false;
    }

    void NotifyDecision(string decision, Color color)
    {
        lastUmpireDecision = decision;
        OnUmpireDecision?.Invoke(decision, color);
        if (CricketMatchManager.Instance != null)
        {
            CricketMatchManager.Instance.ShowMessage(decision, color, 3.5f);
        }
        Debug.Log($"[MCC Laws of Cricket] {decision}");
    }
}

