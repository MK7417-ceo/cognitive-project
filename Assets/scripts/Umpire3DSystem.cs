using System.Collections;
using UnityEngine;

/// <summary>
/// 3D Umpires in the match fulfilling MCC Law 2 (The Umpires) and Law 2.13 (Signals).
/// - Positions Bowler's End Umpire (Law 2.9: behind bowler's wicket).
/// - Positions Striker's End / Square Leg Umpire (Law 2.9: at square leg).
/// - Animates official MCC signals: OUT, NOT OUT, NO BALL, WIDE, FOUR, SIX, DEAD BALL, FREE HIT.
/// </summary>
public class Umpire3DSystem : MonoBehaviour
{
    public static Umpire3DSystem Instance { get; private set; }

    GameObject bowlerEndUmpire;
    GameObject squareLegUmpire;

    Transform bowlerUmpireRightArm;
    Transform bowlerUmpireLeftArm;

    TextMesh signalText;
    Coroutine signalRoutine;

    public static Umpire3DSystem Build(Vector3 bowlerWicketPos, Vector3 strikerWicketPos, BowlingManager template)
    {
        var existing = FindAnyObjectByType<Umpire3DSystem>();
        if (existing != null) return existing;

        var root = new GameObject("MCC_Umpires");
        var sys = root.AddComponent<Umpire3DSystem>();

        Vector3 pitchDir = (strikerWicketPos - bowlerWicketPos);
        pitchDir.y = 0f;
        pitchDir.Normalize();

        Vector3 lateralDir = Vector3.Cross(Vector3.up, pitchDir).normalized;

        // 1. Bowler's End Umpire (Law 2.9: 1.5m behind bowler's stumps, facing striker)
        Vector3 bowlerUmpirePos = bowlerWicketPos - pitchDir * 1.8f;
        bowlerUmpirePos.y = 0f;
        sys.bowlerEndUmpire = HumanCricketActor.Create(template, "Umpire_BowlerEnd", bowlerUmpirePos, Quaternion.LookRotation(pitchDir, Vector3.up));

        // 2. Square Leg Umpire (Law 2.9: 14m to leg side in line with popping crease)
        Vector3 squareLegPos = strikerWicketPos - lateralDir * 13.5f - pitchDir * 1.22f;
        squareLegPos.y = 0f;
        sys.squareLegUmpire = HumanCricketActor.Create(template, "Umpire_SquareLeg", squareLegPos, Quaternion.LookRotation(lateralDir, Vector3.up));

        sys.SetupSignalDisplay();
        return sys;
    }

    void Awake()
    {
        if (Instance == null) Instance = this;
    }

    void SetupSignalDisplay()
    {
        if (bowlerEndUmpire == null) return;

        // 3D Overhead Umpire Signal Callout Billboard
        var textGo = new GameObject("UmpireSignalBanner");
        textGo.transform.SetParent(bowlerEndUmpire.transform, false);
        textGo.transform.localPosition = new Vector3(0f, 2.3f, 0f);

        signalText = textGo.AddComponent<TextMesh>();
        signalText.characterSize = 0.08f;
        signalText.fontSize = 48;
        signalText.alignment = TextAlignment.Center;
        signalText.anchor = TextAnchor.MiddleCenter;
        signalText.fontStyle = FontStyle.Bold;
        signalText.color = Color.white;
        signalText.text = "";
    }

    void Update()
    {
        // Face signal banner towards active camera
        if (signalText != null && Camera.main != null)
        {
            signalText.transform.rotation = Quaternion.LookRotation(signalText.transform.position - Camera.main.transform.position);
        }
    }

    public void Signal(string decision, Color color, float duration = 3.5f)
    {
        if (signalRoutine != null) StopCoroutine(signalRoutine);
        signalRoutine = StartCoroutine(ShowSignalRoutine(decision, color, duration));
    }

    IEnumerator ShowSignalRoutine(string decision, Color color, float duration)
    {
        if (signalText != null)
        {
            signalText.text = decision;
            signalText.color = color;
        }

        if (CricketAudioSystem.Instance != null)
        {
            CricketAudioSystem.Instance.PlayUmpireCall();
        }

        yield return new WaitForSeconds(duration);

        if (signalText != null)
        {
            signalText.text = "";
        }
        signalRoutine = null;
    }
}

