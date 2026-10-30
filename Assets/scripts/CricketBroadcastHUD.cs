using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Professional TV broadcast style HUD with authentic live scorecards,
/// over ball-tracker (e.g. [ 1 ][ • ][ 4 ][ Wd ][ W ][ 6 ]), ball speed gun,
/// and Hawk-Eye DRS 3D review banner conforming to MCC Law 31 & 36.
/// </summary>
public class CricketBroadcastHUD : MonoBehaviour
{
    public static CricketBroadcastHUD Instance { get; private set; }

    Text matchScoreText;
    Text batterStatsText;
    Text bowlerStatsText;
    Text overTimelineText;
    Text drsBannerText;

    float drsTimer = 0f;
    readonly List<string> currentOverBalls = new List<string>();

    void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }

        BuildBroadcastUI();
    }

    void BuildBroadcastUI()
    {
        var canvasGo = new GameObject("CricketBroadcastCanvas");
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvasGo.AddComponent<CanvasScaler>();
        canvasGo.AddComponent<GraphicRaycaster>();

        // 1. Bottom Broadcast Ticker Bar
        var tickerBg = new GameObject("BroadcastTickerBG");
        tickerBg.transform.SetParent(canvasGo.transform, false);
        var bgImage = tickerBg.AddComponent<Image>();
        bgImage.color = new Color(0.05f, 0.08f, 0.15f, 0.88f); // deep navy broadcast bar

        RectTransform bgRect = tickerBg.GetComponent<RectTransform>();
        bgRect.anchorMin = new Vector2(0.05f, 0.02f);
        bgRect.anchorMax = new Vector2(0.95f, 0.12f);
        bgRect.offsetMin = Vector2.zero;
        bgRect.offsetMax = Vector2.zero;

        // Score Section
        matchScoreText = CreateTextElement(tickerBg.transform, new Vector2(0.02f, 0.1f), new Vector2(0.32f, 0.9f), 28, TextAnchor.MiddleLeft, FontStyle.Bold, Color.white);

        // Batter Section
        batterStatsText = CreateTextElement(tickerBg.transform, new Vector2(0.34f, 0.1f), new Vector2(0.68f, 0.9f), 20, TextAnchor.MiddleLeft, FontStyle.Normal, new Color(0.9f, 0.9f, 0.9f));

        // Bowler Section
        bowlerStatsText = CreateTextElement(tickerBg.transform, new Vector2(0.70f, 0.1f), new Vector2(0.98f, 0.9f), 20, TextAnchor.MiddleRight, FontStyle.Normal, Color.yellow);

        // 2. Over Ball-by-Ball Tracker (Top Right)
        var overBg = new GameObject("OverTrackerBG");
        overBg.transform.SetParent(canvasGo.transform, false);
        var overImg = overBg.AddComponent<Image>();
        overImg.color = new Color(0.08f, 0.12f, 0.2f, 0.82f);

        RectTransform overRect = overBg.GetComponent<RectTransform>();
        overRect.anchorMin = new Vector2(0.65f, 0.90f);
        overRect.anchorMax = new Vector2(0.97f, 0.97f);
        overRect.offsetMin = Vector2.zero;
        overRect.offsetMax = Vector2.zero;

        overTimelineText = CreateTextElement(overBg.transform, new Vector2(0.05f, 0f), new Vector2(0.95f, 1f), 20, TextAnchor.MiddleCenter, FontStyle.Bold, Color.cyan);
        overTimelineText.text = "THIS OVER: [ • ]";

        // 3. DRS / Decision Review Banner (Center)
        var drsBg = new GameObject("DRS_BannerBG");
        drsBg.transform.SetParent(canvasGo.transform, false);
        var drsImg = drsBg.AddComponent<Image>();
        drsImg.color = new Color(0.02f, 0.04f, 0.08f, 0.92f);

        RectTransform drsRect = drsBg.GetComponent<RectTransform>();
        drsRect.anchorMin = new Vector2(0.25f, 0.65f);
        drsRect.anchorMax = new Vector2(0.75f, 0.85f);
        drsRect.offsetMin = Vector2.zero;
        drsRect.offsetMax = Vector2.zero;

        drsBannerText = CreateTextElement(drsBg.transform, new Vector2(0.05f, 0.05f), new Vector2(0.95f, 0.95f), 22, TextAnchor.MiddleCenter, FontStyle.Bold, Color.yellow);
        drsBg.SetActive(false);
    }

    Text CreateTextElement(Transform parent, Vector2 anchorMin, Vector2 anchorMax, int fontSize, TextAnchor alignment, FontStyle style, Color color)
    {
        var go = new GameObject("TextElem");
        go.transform.SetParent(parent, false);

        var txt = go.AddComponent<Text>();
        txt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        txt.fontSize = fontSize;
        txt.alignment = alignment;
        txt.fontStyle = style;
        txt.color = color;

        RectTransform rt = txt.rectTransform;
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;

        return txt;
    }

    void Update()
    {
        if (drsTimer > 0f)
        {
            drsTimer -= Time.deltaTime;
            if (drsTimer <= 0f && drsBannerText != null)
            {
                drsBannerText.transform.parent.gameObject.SetActive(false);
            }
        }
    }

    public void UpdateScore(int runs, int wickets, int legalBalls, int oversLimit, int strikerRuns, int strikerBalls, string bowlerName, float bowlerSpeedKmH)
    {
        int completedOvers = legalBalls / 6;
        int remainingBalls = legalBalls % 6;
        float crr = legalBalls > 0 ? ((float)runs / legalBalls) * 6f : 0f;

        if (matchScoreText != null)
        {
            matchScoreText.text = $"<b>T20 CRICKET</b>  {runs}/{wickets}\nOvers: {completedOvers}.{remainingBalls}/{oversLimit}   CRR: {crr:F2}";
        }

        if (batterStatsText != null)
        {
            float sr = strikerBalls > 0 ? ((float)strikerRuns / strikerBalls) * 100f : 0f;
            batterStatsText.text = $"<b>BATTER*</b>: {strikerRuns} ({strikerBalls}b)   SR: {sr:F1}";
        }

        if (bowlerStatsText != null)
        {
            bowlerStatsText.text = $"<b>BOWLER</b>: {bowlerName}\nSpeed: {bowlerSpeedKmH:F1} km/h";
        }
    }

    public void RecordBallInOver(string symbol)
    {
        currentOverBalls.Add(symbol);
        if (currentOverBalls.Count > 10) currentOverBalls.RemoveAt(0);

        string line = "THIS OVER: ";
        foreach (var b in currentOverBalls)
        {
            line += $"[{b}] ";
        }
        if (overTimelineText != null) overTimelineText.text = line;
    }

    public void ClearOverTimeline()
    {
        currentOverBalls.Clear();
        if (overTimelineText != null) overTimelineText.text = "THIS OVER: [ • ]";
    }

    public void ShowHawkEyeLBW(MCCLawsManager.LBWDecisionData data)
    {
        if (drsBannerText == null) return;

        string pitchStatus = data.pitchedInLine ? "<color=#00FF00>IN LINE</color>" : "<color=#FF5555>OUTSIDE OFF</color>";
        string impactStatus = data.impactInLine ? "<color=#00FF00>IN LINE</color>" : "<color=#FF5555>OUTSIDE</color>";
        string wicketStatus = data.wicketsHitting ? "<color=#00FF00>HITTING WICKETS</color>" : "<color=#FF5555>MISSING</color>";
        string verdict = data.isOut ? "<color=#FF2222>DECISION: OUT (LBW)</color>" : "<color=#22FF22>DECISION: NOT OUT</color>";

        drsBannerText.text = $"<b>HAWK-EYE DRS REVIEW</b> (MCC Law 36)\nPitching: {pitchStatus}  |  Impact: {impactStatus}\nWickets: {wicketStatus}\n<b>{verdict}</b>";
        drsBannerText.transform.parent.gameObject.SetActive(true);
        drsTimer = 5.0f;
    }
}

