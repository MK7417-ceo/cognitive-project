using System.Collections;
using UnityEngine;

/// <summary>
/// Item 5 — REMOVE THE SCENE BATSMAN: the ONLY batsman is the real VR
/// player wearing the headset.
///
/// At runtime the scene's AI batsman model (the "batsman" prefab instance
/// carrying PlayerMovement) is hidden: its renderers, Animator, keyboard
/// input and colliders are disabled, so no fake batsman is ever visible,
/// animated, movable or hittable. The root GameObject stays ACTIVE at the
/// crease as the logical striker anchor — PitchCentre, the wide guard
/// position, the cameras, the run controller and the WCC2 lookups all read
/// its transform, and the non-striker visual clone ("NonStrikerBatter")
/// is built FROM this model, so the root must never be destroyed or
/// deactivated. The BatHolder subtree is never touched: the bat lives
/// there in the PC fallback, and SnapSceneBatToHand moves it to the
/// tracked VR right hand when a headset is present.
///
/// Runs three frames after Start (called from CricketMatchManager):
/// frame 1 is the scale normalization (it measures the striker's
/// renderers) and the non-striker clone is built in Start, so hiding
/// must happen after both.
///
/// Known consequence: the ball can no longer collide with the fake
/// body, so BallHitPhysics' body-contact LBW check stops firing. That
/// check was hitting a fake body anyway — the real player's body is not
/// tracked — so a real LBW needs a future XR-Origin-based check, not
/// this model.
/// </summary>
public static class VRBatsmanVisibility
{
    /// <summary>True once the scene batsman model has been hidden this run.</summary>
    public static bool IsSceneBatsmanHidden { get; private set; }

    public static IEnumerator HideSceneBatsmanNextFrames()
    {
        // Frame 1: PlayerScaleNormalizer measures the striker's renderers.
        // Start: BattingRunController builds the non-striker clone from it.
        // Hide only after both, so neither sees a hidden model.
        yield return null;
        yield return null;
        yield return null;
        HideSceneBatsman();
    }

    public static void HideSceneBatsman()
    {
        Transform striker = FindStriker();
        if (striker == null)
        {
            Debug.LogWarning("[VRBatsman] no scene batsman found; nothing hidden.");
            return;
        }

        int renderers = 0, animators = 0, colliders = 0, bodies = 0;

        // Body visuals off — everything except the BatHolder subtree,
        // where the bat lives (PC fallback) and where SnapSceneBatToHand
        // picks it up from.
        foreach (var r in striker.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || IsUnderBatHolder(r.transform, striker)) continue;
            r.enabled = false;
            renderers++;
        }

        foreach (var a in striker.GetComponentsInChildren<Animator>(true))
        {
            if (a == null || IsUnderBatHolder(a.transform, striker)) continue;
            a.enabled = false;
            animators++;
        }

        // Keyboard input off: A/D would otherwise drift the hidden model
        // sideways across the crease.
        foreach (var p in striker.GetComponentsInChildren<PlayerMovement>(true))
        {
            if (p != null) p.enabled = false;
        }

        // The fake body must not stop the ball or trigger body-LBW.
        foreach (var c in striker.GetComponentsInChildren<Collider>(true))
        {
            if (c == null || IsUnderBatHolder(c.transform, striker)) continue;
            c.enabled = false;
            colliders++;
        }

        foreach (var rb in striker.GetComponentsInChildren<Rigidbody>(true))
        {
            if (rb == null || IsUnderBatHolder(rb.transform, striker)) continue;
            rb.isKinematic = true;
            rb.detectCollisions = false;
            bodies++;
        }

        // The non-striker is a separate visual clone and must stay visible.
        // (It is built from the striker in Start, before this runs, so it
        // is unaffected — this is a safeguard, not a fix-up.)
        var nonStriker = GameObject.Find("NonStrikerBatter");
        if (nonStriker != null)
        {
            foreach (var r in nonStriker.GetComponentsInChildren<Renderer>(true))
                if (r != null) r.enabled = true;
        }

        IsSceneBatsmanHidden = true;
        Debug.Log($"[VRBatsman] scene batsman '{striker.name}' hidden " +
            $"({renderers} renderers, {animators} animators, {colliders} colliders, {bodies} rigidbodies off). " +
            "The only batsman now is the VR player; non-striker visual kept.");
    }

    static Transform FindStriker()
    {
        foreach (var p in Object.FindObjectsByType<PlayerMovement>(FindObjectsInactive.Include))
        {
            if (p != null && !p.gameObject.name.Contains("NonStriker"))
                return p.transform;
        }
        return null;
    }

    static bool IsUnderBatHolder(Transform t, Transform root)
    {
        Transform cur = t;
        while (cur != null && cur != root)
        {
            if (cur.name == "BatHolder") return true;
            cur = cur.parent;
        }
        return false;
    }
}
