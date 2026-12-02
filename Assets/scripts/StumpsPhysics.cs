using System.Collections;
using UnityEngine;

/// <summary>
/// Adds hit detection to the scene's main yellow V-shaped wicket. The scene
/// supplies the visible wicket; this component adds only the wicket trigger.
/// </summary>
public class StumpsPhysics : MonoBehaviour
{
    bool knocked;

    /// <summary>Add hit detection at the scene's main wicket target.</summary>
    public static StumpsPhysics Build(Vector3 wicketPosition, Vector3 bowlerPos)
    {
        var existing = FindAnyObjectByType<StumpsPhysics>();
        if (existing != null) return existing;

        Vector3 away = wicketPosition - bowlerPos;
        away.y = 0f;
        if (away.sqrMagnitude < 0.01f) away = Vector3.back;
        away.Normalize();

        var root = new GameObject("MainWicketHitZone");
        root.transform.position = wicketPosition;
        root.transform.rotation = Quaternion.LookRotation(away, Vector3.up);

        var stumps = root.AddComponent<StumpsPhysics>();
        stumps.Construct();
        Debug.Log($"StumpsPhysics: main wicket hit zone attached at {wicketPosition}");
        return stumps;
    }

    void Construct()
    {
        // The yellow V-shaped scene mesh is the visible wicket. This trigger
        // makes that same location the wicket used by the ball and keeper logic.
        // Item 4: the trigger now matches the REAL wicket envelope (MCC Law 8:
        // 0.2286 m wide, 0.7112 m high + bails) instead of the old 0.8 m wide
        // x 1.2 m tall box, which called balls bowled that passed up to ~0.3 m
        // wide of — or over the top of — the stumps. Width 0.36 m covers the
        // stumps (0.2286 m) plus the ball's radius on each side, so any ball
        // that can physically touch a stump or bail passes through this zone;
        // height 0.8 m covers the bails (top ~0.73 m). Depth 0.6 m is kept so
        // the swept (Continuous) ball cannot skip the zone in one physics step.
        var zone = new GameObject("WicketZone");
        zone.transform.SetParent(transform, false);
        zone.transform.localPosition = new Vector3(0f, 0.4f, 0f);
        var trigger = zone.AddComponent<BoxCollider>();
        trigger.size = new Vector3(0.36f, 0.8f, 0.6f);
        trigger.isTrigger = true;
        zone.AddComponent<WicketZone>();
    }

    /// <summary>Disable the wicket trigger after a bowled dismissal.</summary>
    public void KnockDown(Vector3 ballVelocity)
    {
        KnockDown(ballVelocity, transform.position + Vector3.up * 0.35f);
    }

    /// <summary>
    /// Item 4: a bowled dismissal now also breaks the VISIBLE wicket — the
    /// physical stumps/bails (MCC Law 8) fly off with rigid-body physics
    /// instead of only switching a trigger off. <paramref name="hitPoint"/>
    /// picks which stump is knocked loose. The trigger re-arms after 4.5 s,
    /// matching PhysicalStumps' own reset, so a ball cannot be called bowled
    /// while the stumps are still lying on the ground.
    /// </summary>
    public void KnockDown(Vector3 ballVelocity, Vector3 hitPoint)
    {
        if (knocked) return;
        knocked = true;

        var zone = GetComponentInChildren<WicketZone>();
        if (zone != null)
        {
            var zoneCollider = zone.GetComponent<Collider>();
            if (zoneCollider != null) zoneCollider.enabled = false;
        }

        // Break the visible physical wicket. No-op if StumpHitDetector
        // already broke it on the solid stump collision, or if no physical
        // wicket was built and only the static scene wicket exists.
        PhysicalStumps.StrikerWickets?.BreakWicket(hitPoint, ballVelocity, byBat: false);

        Debug.Log("StumpsPhysics: BOWLED! Main wicket hit.");
        StartCoroutine(RestoreWicket());
    }

    IEnumerator RestoreWicket()
    {
        // The yellow wicket mesh is static in this scene. Re-arm its hit zone
        // after the dismissal so later deliveries can still take wickets.
        // 4.5 s matches PhysicalStumps.ResetWicketAfterDelay: the trigger
        // must not re-arm while the physical stumps are still on the ground.
        yield return new WaitForSeconds(4.5f);
        knocked = false;
        var zone = GetComponentInChildren<WicketZone>();
        if (zone != null)
        {
            var zoneCollider = zone.GetComponent<Collider>();
            if (zoneCollider != null) zoneCollider.enabled = true;
        }
    }
}

/// <summary>Marks the trigger volume around the main wicket.</summary>
public class WicketZone : MonoBehaviour { }
