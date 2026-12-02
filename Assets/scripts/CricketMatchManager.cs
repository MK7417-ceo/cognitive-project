using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Scene-level manager for real cricket physics:
/// builds the stumps, attaches swing tracking to the bat,
/// hooks every bowled ball, and shows BOWLED / FOUR / SIX messages.
/// Everything is wired at runtime — no scene edits needed.
/// </summary>
public class CricketMatchManager : MonoBehaviour
{
    public static CricketMatchManager Instance { get; private set; }

    [Header("Boundary")]
    [Tooltip("Distance from pitch centre counted as the boundary, in metres. Real-world (Law 19): 70 m, inside the 59.44-82.29 m legal range. Must match the visual ground: RealGroundSize scales the grass disc and boundary ring to this radius.")]
    public float boundaryRadius = 70f;

    [Header("Match Rules")]
    [Min(1)] public int oversPerInnings = 5;
    [Min(1)] public int wicketsPerInnings = 10;
    [Range(1, 2)] public int inningsPerMatch = 2;

    public StumpsPhysics Stumps { get; private set; }

    /// <summary>
    /// Item 4: the physical 3-stump + 2-bail wicket at the striker's end
    /// (MCC Law 8). This is the VISIBLE wicket whose bails fly and whose
    /// stump is knocked loose when the ball strikes it. <see cref="Stumps"/>
    /// is the invisible trigger zone used for reliable hit detection.
    /// </summary>
    public PhysicalStumps PhysicalWicket { get; private set; }

    public Vector3 PitchCentre { get; private set; }

    Text bigMessage;
    Text speedLabel;
    Text scoreLabel;
    float messageTimer;
    string matchResultMessage = "";
    BattingRunController battingRuns;
    readonly HashSet<EntityId> resolvedBalls = new HashSet<EntityId>();
    readonly Dictionary<EntityId, int> runCallsByBall = new Dictionary<EntityId, int>();

    public int Runs { get; private set; }
    public int Wickets { get; private set; }
    public int Extras { get; private set; }
    public int LegalBalls { get; private set; }
    public int InningsNumber { get; private set; } = 1;
    public int FirstInningsRuns { get; private set; }
    public bool InningsComplete { get; private set; }
    public bool MatchComplete { get; private set; }

    public enum DeliveryResult { Dot, Runs, BoundaryFour, BoundarySix, Wicket, RunOut, Wide, NoBall }

    public bool IsRunInProgress => battingRuns != null && battingRuns.IsRunning;

    void Awake()
    {
        Instance = this;

        // Item 7: real-world ground size first — it moves the bowler's-end
        // stumps to 20.12 m and scales the visual ground to a 70 m boundary
        // before any Start-phase system reads positions or sizes.
        RealGroundSize.Ensure();

        BuildUI();

        // MCC Laws of Cricket Core Systems
        if (FindAnyObjectByType<CricketAudioSystem>() == null)
        {
            var audioGo = new GameObject("CricketAudioSystem");
            audioGo.AddComponent<CricketAudioSystem>();
        }
        if (FindAnyObjectByType<MCCLawsManager>() == null)
        {
            var lawsGo = new GameObject("MCCLawsManager");
            lawsGo.AddComponent<MCCLawsManager>();
        }
        if (FindAnyObjectByType<CricketBroadcastHUD>() == null)
        {
            var hudGo = new GameObject("CricketBroadcastHUD");
            hudGo.AddComponent<CricketBroadcastHUD>();
        }
    }

    void Start()
    {
        Vector3 bowlerPos = new Vector3(2.23f, 0f, -6.93f);
        var activeBowler = FindAnyObjectByType<BowlingManager>();
        if (activeBowler != null)
        {
            bowlerPos = activeBowler.transform.position;
        }
        else
        {
            var anyBowler = FindAnyObjectByType<BowlingManager>(FindObjectsInactive.Include);
            if (anyBowler != null) bowlerPos = anyBowler.transform.position;
            else
            {
                var bGo = GameObject.Find("Bowler");
                if (bGo != null) bowlerPos = bGo.transform.position;
            }
        }

        Vector3 batsmanPos = new Vector3(-13.3f, 0f, 2.1f);
        var batsman = FindAnyObjectByType<PlayerMovement>(FindObjectsInactive.Include);
        if (batsman != null)
        {
            batsman.transform.localScale = Vector3.one; // Standard human proportions (no giant batsman)
            batsmanPos = batsman.transform.position;
        }

        // Standardize all bowlers to normal human scale (no miniature/tiny bowlers)
        foreach (var b in FindObjectsByType<BowlingManager>(FindObjectsInactive.Include))
        {
            if (b != null) b.transform.localScale = Vector3.one;
        }

        // Provisional pitch centre, recomputed from the stumps below once
        // they are built. The old bowler/batsman midpoint is NOT the pitch
        // centre — the scene batsman stands ~11 m off the pitch.
        Vector3 pc = (bowlerPos + batsmanPos) * 0.5f;
        pc.y = 0f;
        PitchCentre = pc;

        BowlingManager humanTemplate = FindHumanBowlerTemplate();
        if (humanTemplate == null)
            Debug.LogWarning("CricketMatchManager: no humanoid template found; match scoring and ball play will continue without generated keeper/fielders.");

        // Find the authentic pitch wicket on the pitch turf
        var pitchWicketObj = GameObject.Find("stumps batsman side") ?? GameObject.Find("StumpTarget");
        if (pitchWicketObj == null)
        {
            Debug.LogError("CricketMatchManager: pitch wicket is missing.");
            StartCoroutine(WatchForBalls());
            return;
        }

        Vector3 pitchWicketPos = pitchWicketObj.transform.position;

        // Item 4: the physical 3-stump + 2-bail wicket is the visible wicket
        // now — it is built below and must NOT be destroyed here. It used to
        // be deleted and replaced by the invisible trigger alone, so the
        // stumps could never visibly fall. Only duplicate crease markings
        // are cleaned up; PhysicalStumps.Build removes its own duplicate.
        var extraCreases = GameObject.Find("MCC_Crease_Markings");
        if (extraCreases != null) Destroy(extraCreases);

        // Attach hit detection trigger directly to the real pitch wicket
        try
        {
            Stumps = StumpsPhysics.Build(pitchWicketPos, bowlerPos);
        }
        catch (System.Exception e)
        {
            Debug.LogError($"CricketMatchManager: stumps build failed: {e.Message}\n{e.StackTrace}");
        }

        // Item 4: build the physical 3-stump + 2-bail wicket at the same spot
        // (MCC Law 8: 0.7112 m high, 0.2286 m wide). The trigger above detects
        // the hit reliably; this is the visible wicket whose bails fly and
        // whose stump is knocked loose when the ball strikes it. Build hides
        // the scene's static stumps/bails renderers and aligns to their exact
        // crease position. If it fails, fall back to the static wicket so the
        // match still has a visible wicket (the trigger still detects hits).
        // Pitch direction from the two stump sets (never from the bowler's
        // position): the wicket must face along the pitch, and the bowler's
        // scene placement must not rotate it.
        Vector3 pitchDir = Vector3.forward;
        var bowlerStumpsForDir = GameObject.Find("Stumps baller side");
        if (bowlerStumpsForDir != null)
        {
            pitchDir = bowlerStumpsForDir.transform.position - pitchWicketPos;
            pitchDir.y = 0f;
        }
        if (pitchDir.sqrMagnitude < 0.01f)
        {
            pitchDir = pitchWicketPos - bowlerPos;
            pitchDir.y = 0f;
        }
        if (pitchDir.sqrMagnitude < 0.01f) pitchDir = Vector3.forward;
        pitchDir.Normalize();
        try
        {
            PhysicalWicket = PhysicalStumps.Build(pitchWicketPos, pitchDir, isStrikerEnd: true);
        }
        catch (System.Exception e)
        {
            Debug.LogError($"CricketMatchManager: physical wicket build failed: {e.Message}\n{e.StackTrace}");
            var pitchStumps = GameObject.Find("stumps batsman side");
            if (pitchStumps != null)
            {
                foreach (var r in pitchStumps.GetComponentsInChildren<Renderer>(true))
                    r.enabled = true;
            }
            var pitchBails = GameObject.Find("bails");
            if (pitchBails != null)
            {
                foreach (var r in pitchBails.GetComponentsInChildren<Renderer>(true))
                    r.enabled = true;
            }
        }

        // Physical wickets at BOTH ends: PhysicalStumps.Build only hides
        // the striker's-end static stumps, so the bowler's-end static
        // stumps would stay visible (and oversized) forever. Build the
        // physical non-striker wicket here and hide the static bowler's-end
        // stumps the same way. The non-striker wicket faces the striker.
        try
        {
            var bowlerStumpsObj = GameObject.Find("Stumps baller side");
            if (bowlerStumpsObj != null)
            {
                Vector3 bowlerStumpsPos = bowlerStumpsObj.transform.position;
                PhysicalStumps.Build(bowlerStumpsPos, -pitchDir, isStrikerEnd: false);
                foreach (var r in bowlerStumpsObj.GetComponentsInChildren<Renderer>(true))
                    r.enabled = false;
                Debug.Log($"CricketMatchManager: physical wickets built at both ends (stump height 0.7112 m): striker at {pitchWicketPos}, non-striker at {bowlerStumpsPos}.");
            }
            else
            {
                Debug.LogWarning("CricketMatchManager: 'Stumps baller side' not found; non-striker physical wicket not built.");
            }
        }
        catch (System.Exception e)
        {
            Debug.LogError($"CricketMatchManager: non-striker wicket build failed: {e.Message}\n{e.StackTrace}");
        }

        // Item 7: true pitch centre — midpoint of the two stump sets (20.12 m
        // apart after RealGroundSize). The boundary is measured from here, so
        // it must be the real pitch centre, not the bowler/batsman midpoint.
        if (Stumps != null)
        {
            var bowlerStumps = GameObject.Find("Stumps baller side");
            Vector3 bowlerEnd = bowlerStumps != null
                ? bowlerStumps.transform.position : bowlerPos;
            Vector3 truePc = (Stumps.transform.position + bowlerEnd) * 0.5f;
            truePc.y = 0f;
            PitchCentre = truePc;
            Debug.Log($"CricketMatchManager: PitchCentre corrected to {PitchCentre} (midpoint of the stumps).");
        }

        try
        {
            // Put every pitch target on the true bowler->stumps line, so balls
            // stop spraying wide and actually threaten the wicket. Each length
            // keeps its character (yorker full, bouncer short), only the LINE
            // is corrected. Runs before the first ball is released.
            if (Stumps != null)
                CorrectPitchTargets(bowlerPos, Stumps.transform.position);
        }
        catch (System.Exception e)
        {
            Debug.LogError($"CricketMatchManager: pitch-target correction failed: {e.Message}");
        }

        try
        {
            // Wicket-keeper behind the stumps: tracks the ball, steps out,
            // and catches edges / leaves.
            if (Stumps != null && humanTemplate != null)
            {
                Vector3 awayDir = Stumps.transform.position - bowlerPos;
                awayDir.y = 0f;
                if (awayDir.sqrMagnitude < 0.01f) awayDir = Vector3.back;
                awayDir.Normalize();
                WicketKeeper.Build(Stumps.transform.position, awayDir, humanTemplate);
            }
        }
        catch (System.Exception e)
        {
            Debug.LogError($"CricketMatchManager: keeper build failed: {e.Message}");
        }

        try
        {
            if (Stumps != null && humanTemplate != null)
                FieldingManager.Build(bowlerPos, Stumps.transform.position, humanTemplate);
        }
        catch (System.Exception e)
        {
            Debug.LogError($"CricketMatchManager: fielder setup failed: {e.Message}");
        }

        try
        {
            // Bat swing tracking (mouse swing and VR grab both move the bat transform).
            var snap = FindAnyObjectByType<SnapSceneBatToHand>();
            if (snap != null && snap.batInstance != null &&
                snap.batInstance.GetComponent<BatSwingTracker>() == null)
            {
                snap.batInstance.AddComponent<BatSwingTracker>();
            }
        }
        catch (System.Exception e)
        {
            Debug.LogError($"CricketMatchManager: bat tracker hook failed: {e.Message}");
        }

        try
        {
            var nonStrikerCrease = GameObject.Find("CreaseTarget");
            if (batsman != null && nonStrikerCrease != null)
                battingRuns = BattingRunController.Build(batsman, nonStrikerCrease.transform.position);
            else
                Debug.LogWarning("CricketMatchManager: running between wickets is unavailable; batsman or CreaseTarget is missing.");
        }
        catch (System.Exception e)
        {
            Debug.LogError($"CricketMatchManager: batting-run setup failed: {e.Message}");
        }

        // Clean up any extra / duplicate crease markings from previous runs.
        // The physical wicket is NOT destroyed here (item 4) — it is the
        // visible wicket, and PhysicalStumps.Build removes its own duplicate.
        var lingeringCreases = GameObject.Find("MCC_Crease_Markings");
        if (lingeringCreases != null) Destroy(lingeringCreases);

        try
        {
            // 3D Umpires (MCC Law 2 & 2.13) positioned relative to the real pitch wicket
            if (humanTemplate != null && Stumps != null)
                Umpire3DSystem.Build(bowlerPos, Stumps.transform.position, humanTemplate);
        }
        catch (System.Exception e)
        {
            Debug.LogError($"CricketMatchManager: umpire 3D setup failed: {e.Message}");
        }

        StartCoroutine(WatchForBalls());
        Debug.Log("CricketMatchManager: all match systems started.");

        // One frame later, normalize every human actor to real-cricket size
        // against the stumps (Law 8: 0.7112 m) and hide the striker's own
        // body from the first-person camera. Runs after all Start-phase
        // runtime actors exist (fielders, keeper, umpires, non-striker clone).
        StartCoroutine(PlayerScaleNormalizer.NormalizeNextFrame());

        // Item 5: the only batsman is the real VR player. Hide the scene
        // batsman model a few frames later (after normalization measures it
        // and the non-striker clone is built from it). Its root stays as
        // the logical striker anchor at the crease.
        StartCoroutine(VRBatsmanVisibility.HideSceneBatsmanNextFrames());
    }

    BowlingManager FindHumanBowlerTemplate()
    {
        var bowlers = FindObjectsByType<BowlingManager>(FindObjectsInactive.Include);
        foreach (var bowler in bowlers)
        {
            if (bowler == null || bowler.animator == null) continue;
            if (bowler.animator.GetComponentInChildren<SkinnedMeshRenderer>(true) != null)
                return bowler;
        }
        return null;
    }

    // BowlingManager spawns balls via BallThrower; hook each one once.
    IEnumerator WatchForBalls()
    {
        var wait = new WaitForSeconds(0.3f);
        while (true)
        {
            foreach (var thrower in FindObjectsByType<BallThrower>(FindObjectsInactive.Exclude))
            {
                if (!thrower.enabled || thrower.GetComponent<BallFlightData>() == null) continue;
                if (thrower.GetComponent<BallHitPhysics>() == null)
                    thrower.gameObject.AddComponent<BallHitPhysics>();
            }
            yield return wait;
        }
    }

    // Move the scene's pitch targets onto the real stump line.
    // t = fraction from bowler (0) to stumps (1).
    void CorrectPitchTargets(Vector3 bowlerPos, Vector3 stumpPos)
    {
        SetPitchTarget("YorkerPoint", bowlerPos, stumpPos, 0.90f);
        SetPitchTarget("GoodLengthPoint", bowlerPos, stumpPos, 0.72f);
        SetPitchTarget("ShortLengthPoint", bowlerPos, stumpPos, 0.62f);
        SetPitchTarget("BouncerPoint", bowlerPos, stumpPos, 0.52f);
    }

    void SetPitchTarget(string name, Vector3 a, Vector3 b, float t)
    {
        var go = GameObject.Find(name);
        if (go == null)
        {
            Debug.LogWarning($"CricketMatchManager: pitch target '{name}' not found, line not corrected.");
            return;
        }
        Vector3 p = Vector3.Lerp(a, b, t);
        p.y = 0.05f;
        go.transform.position = p;
        Debug.Log($"CricketMatchManager: {name} corrected to {p} (on stump line)");
    }

    void Update()
    {
        // R calls the batter to run while a struck ball is still live. It
        // works alongside the existing mouse/VR bat controls and camera keys.
        if (!InningsComplete && Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
        {
            GameObject activeBall = BallThrower.ActiveMatchBall;
            BallHitPhysics hitBall = activeBall != null ? activeBall.GetComponent<BallHitPhysics>() : null;
            if (hitBall != null && hitBall.CanCallRun)
                CallRun(hitBall);
        }

        if (messageTimer > 0f)
        {
            messageTimer -= Time.deltaTime;
            if (messageTimer <= 0f && bigMessage != null)
                bigMessage.enabled = false;
        }
    }

    public void ShowMessage(string text, Color color, float seconds = 2.5f)
    {
        if (bigMessage == null) return;
        bigMessage.text = text;
        bigMessage.color = color;
        bigMessage.enabled = true;
        messageTimer = seconds;
    }

    public void ShowSpeed(float metresPerSecond)
    {
        if (speedLabel == null) return;
        speedLabel.text = $"Ball speed: {metresPerSecond * 3.6f:F0} km/h";
    }

    void BuildUI()
    {
        var canvasGo = new GameObject("CricketUI");
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvasGo.AddComponent<CanvasScaler>();
        canvasGo.AddComponent<GraphicRaycaster>();

        bigMessage = MakeText(canvasGo.transform, 64, 120f);
        RectTransform messageRect = bigMessage.rectTransform;
        messageRect.anchorMin = new Vector2(0.04f, 0.5f);
        messageRect.anchorMax = new Vector2(0.96f, 0.5f);
        messageRect.pivot = new Vector2(0.5f, 0.5f);
        messageRect.anchoredPosition = new Vector2(0f, 120f);
        messageRect.sizeDelta = new Vector2(0f, 180f);
        bigMessage.resizeTextForBestFit = true;
        bigMessage.resizeTextMinSize = 24;
        bigMessage.resizeTextMaxSize = 64;
        bigMessage.horizontalOverflow = HorizontalWrapMode.Wrap;
        bigMessage.enabled = false;

        speedLabel = MakeText(canvasGo.transform, 24, -170f);
        speedLabel.alignment = TextAnchor.MiddleCenter;
        speedLabel.text = "";

        scoreLabel = MakeText(canvasGo.transform, 24, 220f);
        scoreLabel.alignment = TextAnchor.UpperLeft;
        RectTransform scoreRect = scoreLabel.rectTransform;
        scoreRect.anchorMin = new Vector2(0f, 1f);
        scoreRect.anchorMax = new Vector2(0f, 1f);
        scoreRect.pivot = new Vector2(0f, 1f);
        scoreRect.anchoredPosition = new Vector2(24f, -20f);
        scoreRect.sizeDelta = new Vector2(560f, 130f);
        scoreLabel.color = Color.white;
        RefreshScoreboard();
    }

    /// <summary>Resolve one delivery exactly once and update the innings score.</summary>
    public void ResolveDelivery(BallHitPhysics ball, DeliveryResult result, int runs = 0, bool legal = true)
    {
        if (InningsComplete || MatchComplete || ball == null || !resolvedBalls.Add(ball.GetEntityId())) return;

        // Cognitive skills (item 12): one per-ball record per resolved delivery.
        if (MatchAnalytics.Instance != null)
            MatchAnalytics.Instance.RecordOutcome(result, runs);

        // A run only counts after both batters reach the opposite crease.
        // Stop any run still in progress before adjudicating the delivery.
        if (battingRuns != null) battingRuns.CancelRun();

        int calledRuns = 0;
        EntityId ballId = ball.GetEntityId();
        if (runCallsByBall.TryGetValue(ballId, out calledRuns))
            runCallsByBall.Remove(ballId);
        // A boundary allowance is the total batter's score for the delivery;
        // don't add already-called runs on top of the four or six. Dismissals
        // also cancel unfinished running. For ordinary/extra deliveries,
        // include any runs the batters had called before the ball was dead.
        if (result != DeliveryResult.Wicket &&
            result != DeliveryResult.RunOut &&
            result != DeliveryResult.BoundaryFour &&
            result != DeliveryResult.BoundarySix)
        {
            Runs += result == DeliveryResult.Runs
                ? Mathf.Max(calledRuns, runs)
                : calledRuns;
        }
        else if (result == DeliveryResult.RunOut)
        {
            // Completed runs count before a run-out; the run currently in
            // progress is cancelled by BattingRunController.CancelRun().
            Runs += calledRuns;
        }

        string hudSymbol = ".";
        switch (result)
        {
            case DeliveryResult.BoundaryFour:
                Runs += 4;
                hudSymbol = "4";
                Umpire3DSystem.Instance?.Signal("FOUR! (Law 19)", Color.yellow);
                break;
            case DeliveryResult.BoundarySix:
                Runs += 6;
                hudSymbol = "6";
                Umpire3DSystem.Instance?.Signal("SIX RUNS! (Law 19)", Color.cyan);
                break;
            case DeliveryResult.Wicket:
                Wickets++;
                hudSymbol = "W";
                Umpire3DSystem.Instance?.Signal("OUT! (Law 32-39)", Color.red);
                break;
            case DeliveryResult.RunOut:
                Wickets++;
                hudSymbol = "W";
                Umpire3DSystem.Instance?.Signal("RUN OUT! (Law 38)", Color.red);
                break;
            case DeliveryResult.Wide:
                Runs++;
                Extras++;
                legal = false;
                hudSymbol = "Wd";
                Umpire3DSystem.Instance?.Signal("WIDE BALL (Law 22)", Color.magenta);
                break;
            case DeliveryResult.NoBall:
                Runs++;
                Extras++;
                legal = false;
                hudSymbol = "Nb";
                Umpire3DSystem.Instance?.Signal("NO BALL! (Law 21)\nFREE HIT", Color.red);
                break;
            case DeliveryResult.Dot:
                hudSymbol = ".";
                Umpire3DSystem.Instance?.Signal("DOT BALL", Color.white, 1.5f);
                break;
            case DeliveryResult.Runs:
                hudSymbol = Mathf.Max(calledRuns, runs).ToString();
                Umpire3DSystem.Instance?.Signal($"{hudSymbol} RUNS", Color.green, 2.0f);
                break;
        }

        if (CricketBroadcastHUD.Instance != null)
        {
            CricketBroadcastHUD.Instance.RecordBallInOver(hudSymbol);
            CricketBroadcastHUD.Instance.UpdateScore(Runs, Wickets, LegalBalls, oversPerInnings, Runs, LegalBalls, "Fast Bowler", 138.5f);
        }

        if (legal)
        {
            LegalBalls++;
            if (ball.DeliveringBowler != null)
                ball.DeliveringBowler.RecordLegalBall();
        }
        RefreshScoreboard();
        bool chaseComplete = InningsNumber > 1 && Runs >= FirstInningsRuns + 1;
        if (chaseComplete)
        {
            InningsComplete = true;
            MatchComplete = true;
            matchResultMessage = "CHASE WON!";
            RefreshScoreboard();
            ShowMessage(matchResultMessage, Color.green, 5f);
            return;
        }

        bool inningsEnded = Wickets >= wicketsPerInnings ||
            LegalBalls >= Mathf.Max(1, oversPerInnings) * 6;
        if (legal && !inningsEnded)
        {
            if (OverManager.Instance != null)
                OverManager.Instance.RecordBall();

            // Batters change strike at the end of every completed over.
            if (LegalBalls > 0 && LegalBalls % 6 == 0)
            {
                if (battingRuns != null) battingRuns.SwapStrike();
                CricketBroadcastHUD.Instance?.ClearOverTimeline();
            }
        }

        if (inningsEnded)
        {
            InningsComplete = true;
            if (InningsNumber < Mathf.Max(1, inningsPerMatch))
            {
                ShowMessage($"INNINGS {InningsNumber} COMPLETE\n{Runs}/{Wickets}", Color.yellow, 4f);
                StartCoroutine(BeginNextInnings());
            }
            else
            {
                MatchComplete = true;
                if (InningsNumber == 1)
                {
                    matchResultMessage = $"INNINGS COMPLETE  {Runs}/{Wickets}";
                    RefreshScoreboard();
                    ShowMessage(matchResultMessage, Color.yellow, 5f);
                }
                else
                {
                    string matchResult = Runs == FirstInningsRuns ? "MATCH TIED" : "DEFENDED!";
                    matchResultMessage = $"{matchResult}  {FirstInningsRuns} - {Runs}";
                    RefreshScoreboard();
                    ShowMessage(matchResultMessage, Color.yellow, 5f);
                }
            }
        }
    }

    IEnumerator BeginNextInnings()
    {
        // Let the last delivery finish its dismissal/boundary animation and
        // leave the one-ball registry before the next innings is unlocked.
        while (BallThrower.ActiveMatchBall != null)
            yield return null;
        yield return new WaitForSeconds(2f);

        FirstInningsRuns = Runs;
        InningsNumber++;
        Runs = 0;
        Wickets = 0;
        Extras = 0;
        LegalBalls = 0;
        runCallsByBall.Clear();
        InningsComplete = false;
        RefreshScoreboard();

        if (OverManager.Instance != null)
            OverManager.Instance.PrepareForNewInnings();
        else
        {
            var activeBowler = FindAnyObjectByType<BowlingManager>();
            if (activeBowler != null) activeBowler.BeginNewInnings();
        }

        ShowMessage($"INNINGS {InningsNumber}\nTARGET {FirstInningsRuns + 1}", Color.yellow, 4f);
    }

    void RefreshScoreboard()
    {
        if (scoreLabel == null) return;
        int pendingRuns = 0;
        foreach (int count in runCallsByBall.Values) pendingRuns += count;
        if (battingRuns != null && battingRuns.IsRunning) pendingRuns++;
        string running = pendingRuns > 0 ? $"\nRUNNING: {pendingRuns}" : "";
        string innings = InningsNumber == 1
            ? "1ST INNINGS"
            : $"2ND INNINGS  TARGET {FirstInningsRuns + 1}  NEED {Mathf.Max(0, FirstInningsRuns + 1 - Runs)}";
        string result = MatchComplete ? $"\n{matchResultMessage}" : "";
        scoreLabel.text = $"{innings}\nSCORE  {Runs}/{Wickets}   OVERS  {LegalBalls / 6}.{LegalBalls % 6}   EXTRAS {Extras}{running}{result}";
    }

    public void CallRun(BallHitPhysics ball)
    {
        if (InningsComplete || ball == null || !ball.CanCallRun)
            return;

        EntityId id = ball.GetEntityId();
        runCallsByBall.TryGetValue(id, out int currentRuns);
        if (currentRuns >= 3 || battingRuns == null || battingRuns.IsRunning) return;

        bool started = battingRuns.TryStartRun(completed =>
        {
            if (!completed || ball == null || !ball.CanCallRun || InningsComplete) return;
            runCallsByBall.TryGetValue(id, out int completedRuns);
            int totalCompletedRuns = completedRuns + 1;
            runCallsByBall[id] = Mathf.Min(3, totalCompletedRuns);
            // The two batters crossed ends; the non-striker is now on strike.
            if ((totalCompletedRuns & 1) == 1)
                battingRuns.SwapStrike();
            RefreshScoreboard();
            ShowMessage("RUN COMPLETED", Color.white, 0.8f);
        });
        if (!started) return;

        RefreshScoreboard();
        ShowMessage("RUN!", Color.white, 1.0f);
    }

    Text MakeText(Transform parent, int fontSize, float yOffset)
    {
        var go = new GameObject("CricketText", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = new Vector2(0f, yOffset);
        rt.sizeDelta = new Vector2(1000f, 180f);

        var t = go.AddComponent<Text>();
        // Unity 6 removed the old Arial.ttf built-in resource.
        t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.fontSize = fontSize;
        t.fontStyle = FontStyle.Bold;
        t.alignment = TextAnchor.MiddleCenter;
        t.color = Color.yellow;
        t.raycastTarget = false;

        var outline = go.AddComponent<Outline>();
        outline.effectColor = Color.black;
        outline.effectDistance = new Vector2(3f, 3f);
        return t;
    }
}

