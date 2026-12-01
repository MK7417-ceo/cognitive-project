using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Normalizes every human actor in the scene to real-cricket size, using the
/// STUMPS as the ruler (MCC Law 8: stumps 0.7112 m tall, 0.2286 m wide).
///
/// Target sizes, all measured against the 0.7112 m stumps:
///   player ~1.7 m tall  = 2.39x stump height
///   bat    0.965 m long = 1.36x stump height (bat itself is not resized here)
///   ball   0.072 m      = 0.10x stump height (ball size lives in the ball prefab)
///
/// Why this exists: the batsman model shipped ~1.43 m tall (2.0x stumps) while
/// the bowler model shipped ~1.8 m tall (2.5x stumps), and the first-person
/// camera sits at the batsman's head inside his own model, so his own
/// arm/leg filled half the screen. This script measures each actor's real
/// rendered height one frame after Start (once all runtime actors exist:
/// fielders, keeper, umpires, non-striker clone) and scales it to 1.7 m,
/// then hides the striker's own body from the first-person camera only
/// (the bat stays visible, so the player still sees what he is holding).
/// </summary>
public static class PlayerScaleNormalizer
{
    /// <summary>MCC Law 8 stump height in metres (28 inches).</summary>
    public const float StumpHeightMeters = 0.7112f;

    /// <summary>Target height for every human player, in metres.</summary>
    public const float TargetPlayerHeightMeters = 1.7f;

    /// <summary>Layer the striker's own body is moved to (set in TagManager).</summary>
    public const string BatsmanSelfLayerName = "BatsmanSelf";

    /// <summary>Call from a MonoBehaviour Start: waits one frame, then normalizes.</summary>
    public static IEnumerator NormalizeNextFrame()
    {
        yield return null;
        NormalizeAll();
    }

    public static void NormalizeAll()
    {
        float ruler = StumpHeightMeters;
        var stumps = Object.FindAnyObjectByType<PhysicalStumps>();
        if (stumps != null && stumps.stumpHeight > 0.01f)
            ruler = stumps.stumpHeight;

        var roots = CollectHumanRoots();
        foreach (var root in roots)
            NormalizeOne(root, ruler);

        HideStrikerFromFirstPersonCamera();
    }

    static List<Transform> CollectHumanRoots()
    {
        var roots = new List<Transform>();

        void Add(Transform t)
        {
            if (t != null && !roots.Contains(t))
                roots.Add(t);
        }

        // Striker + non-striker (PlayerMovement lives on both; the clone is a
        // copy of the striker, so it needs the same normalization).
        foreach (var p in Object.FindObjectsByType<PlayerMovement>(FindObjectsInactive.Include))
            Add(p.transform);

        // Every bowler template instance (fielders are clones of these, but
        // they get their own entries below via DynamicFielder).
        foreach (var b in Object.FindObjectsByType<BowlingManager>(FindObjectsInactive.Include))
            Add(b.transform);

        // Runtime fielders.
        foreach (var f in Object.FindObjectsByType<DynamicFielder>(FindObjectsInactive.Include))
            Add(f.transform);

        // Wicket-keeper.
        foreach (var k in Object.FindObjectsByType<WicketKeeper>(FindObjectsInactive.Include))
            Add(k.transform);

        // Umpires (built from the bowler template by Umpire3DSystem).
        foreach (var name in new[] { "Umpire_BowlerEnd", "Umpire_SquareLeg", "HumanWicketKeeper" })
        {
            var go = GameObject.Find(name);
            Add(go != null ? go.transform : null);
        }

        return roots;
    }

    static void NormalizeOne(Transform root, float ruler)
    {
        float before = MeasureHeightMeters(root);
        if (before <= 0.01f)
        {
            Debug.LogWarning($"[ScaleNormalizer] '{root.name}': no renderers found, skipped.");
            return;
        }

        float factor = TargetPlayerHeightMeters / before;
        root.localScale = root.localScale * factor;

        float after = MeasureHeightMeters(root);
        string role = RoleOf(root);
        Debug.Log($"[ScaleNormalizer] {role} '{root.name}': {before:F2} m = {before / ruler:F2}x stumps -> {after:F2} m = {after / ruler:F2}x stumps (target {TargetPlayerHeightMeters:F2} m = {TargetPlayerHeightMeters / ruler:F2}x).");
    }

    /// <summary>
    /// Height of a human root in world metres, measured along the root's OWN
    /// up axis (local Y). Measuring in local space matters: a fielder lying
    /// flat because of a bad animation pose still has his true height along
    /// local Y, so he is scaled by his real height, not by his prone width.
    /// The bat (BatHolder subtree) is excluded: it is a prop, not the body.
    /// </summary>
    static float MeasureHeightMeters(Transform root)
    {
        var renderers = root.GetComponentsInChildren<Renderer>(true);
        bool any = false;
        float minY = float.MaxValue;
        float maxY = float.MinValue;

        foreach (var r in renderers)
        {
            if (r == null) continue;
            if (IsUnderBatHolder(r.transform, root)) continue;

            Bounds b = r.bounds;
            Vector3 c = b.center;
            Vector3 e = b.extents;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = c + new Vector3(
                    (i & 1) == 0 ? -e.x : e.x,
                    (i & 2) == 0 ? -e.y : e.y,
                    (i & 4) == 0 ? -e.z : e.z);
                float localY = root.InverseTransformPoint(corner).y;
                if (localY < minY) minY = localY;
                if (localY > maxY) maxY = localY;
                any = true;
            }
        }

        if (!any) return 0f;
        // Local height x the root's world scale = world height.
        float localHeight = maxY - minY;
        return localHeight * root.lossyScale.y;
    }

    static bool IsUnderBatHolder(Transform t, Transform root)
    {
        Transform cur = t;
        while (cur != null && cur != root)
        {
            if (cur.name == "BatHolder" || cur.name.ToLowerInvariant().Contains("bat"))
                return true;
            cur = cur.parent;
        }
        return false;
    }

    static string RoleOf(Transform root)
    {
        if (root.GetComponent<PlayerMovement>() != null)
            return root.name.Contains("NonStriker") ? "Non-striker" : "Striker";
        if (root.GetComponent<BowlingManager>() != null) return "Bowler";
        if (root.GetComponent<DynamicFielder>() != null) return "Fielder";
        if (root.GetComponent<WicketKeeper>() != null) return "Wicket-keeper";
        if (root.name.StartsWith("Umpire")) return "Umpire";
        return "Player";
    }

    /// <summary>
    /// The first-person (Main / XR) camera sits at the batsman's head, inside
    /// his own model, so his own torso and arms fill the lens. Move the
    /// striker's body (not the bat) to the BatsmanSelf layer and exclude that
    /// layer from the Main Camera only. Side-on, spider, keeper and broadcast
    /// cameras keep their default mask, so the batsman stays visible there.
    /// </summary>
    static void HideStrikerFromFirstPersonCamera()
    {
        Transform striker = null;
        foreach (var p in Object.FindObjectsByType<PlayerMovement>(FindObjectsInactive.Include))
        {
            if (p != null && !p.gameObject.name.Contains("NonStriker"))
            {
                striker = p.transform;
                break;
            }
        }
        if (striker == null)
        {
            Debug.LogWarning("[ScaleNormalizer] no striker found; first-person self-hide skipped.");
            return;
        }

        int layer = LayerMask.NameToLayer(BatsmanSelfLayerName);
        if (layer < 0)
        {
            Debug.LogWarning($"[ScaleNormalizer] layer '{BatsmanSelfLayerName}' is not defined in TagManager; first-person self-hide skipped.");
            return;
        }

        SetLayerRecursive(striker, layer);

        // The bat must stay visible in first person: put the BatHolder
        // subtree back on the Default layer (it is parented under the
        // batsman's hand, so the recursive set above would hide it too).
        Transform batHolder = striker.Find("BatHolder");
        if (batHolder == null)
        {
            var holderGo = GameObject.Find("BatHolder");
            if (holderGo != null) batHolder = holderGo.transform;
        }
        if (batHolder != null)
            SetLayerRecursive(batHolder, 0);

        var mainCam = Camera.main;
        if (mainCam == null)
        {
            Debug.LogWarning("[ScaleNormalizer] Camera.main not found; first-person self-hide skipped.");
            return;
        }
        mainCam.cullingMask &= ~(1 << layer);
        Debug.Log($"[ScaleNormalizer] striker '{striker.name}' moved to layer '{BatsmanSelfLayerName}' and hidden from first-person camera '{mainCam.name}' (bat kept visible).");
    }

    static void SetLayerRecursive(Transform t, int layer)
    {
        t.gameObject.layer = layer;
        foreach (Transform child in t)
            SetLayerRecursive(child, layer);
    }
}
