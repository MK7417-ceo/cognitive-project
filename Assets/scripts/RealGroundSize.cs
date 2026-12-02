using UnityEngine;

/// <summary>
/// Item 7 — real-world ground size (MCC Laws 6, 7, 8, 19).
///
/// MEASURED in main d79cc6a (1 Dec 2026, from the FBX file itself and
/// SampleScene.unity — not guessed):
///   - Code boundary was 55 m, but the visual grass disc is 76.97 m across
///     (radius 38.49 m) and the visual boundary ring is 70.97 m across
///     (radius 35.49 m). A 55 m boundary was called 16.5 m beyond the grass.
///   - Visual pitch strip is 15.94 m x 5.63 m (real: 20.12 m x 3.05 m) and
///     lies along world X, while the gameplay pitch runs bowler -> striker's
///     stumps, ~8.4 m apart in the scene (also wrong).
///   - Visual stump poles are ~1.65 m tall (real: 0.7112 m); bails sit at ~1.6 m.
///   - Stadium bowl is 168.66 m square, so a 140 m ground disc fits inside it.
///
/// What this does at runtime (Awake, so every Start-phase system sees the
/// corrected geometry):
///   1. Moves the bowler's-end stumps ("Stumps baller side") to exactly
///      20.12 m from the striker's stumps along the gameplay pitch axis,
///      and carries any "bails" sitting at the old bowler's end with them.
///      The Bowler GameObject is deliberately NOT moved here: RunUpController
///      caches the bowler's start position in Awake, and item 2's run-up fix
///      recomputes the bowler's-end crease from the same 20.12 m geometry.
///   2. Moves CreaseTarget (the non-striker's crease) to the bowler's end,
///      2.5 m to the side of the new stumps.
///   3. Scales the visual grass disc and the boundary ring to a 70 m radius
///      about the true pitch centre (plan axes only; heights untouched).
///   4. Resizes the visual pitch strip to 20.12 m x 3.05 m, rotates it onto
///      the gameplay pitch axis and centres it on the pitch centre.
///   5. Scales the visual stump poles to the real 0.7112 m height and
///      re-seats the bails on top of them (y = 0.73 m).
///   6. Logs every before/after number under [RealGroundSize]; anything it
///      cannot identify confidently is logged and SKIPPED, never forced.
///      The visible crease LINES are not built here: in main,
///      CricketMatchManager.Start destroys "MCC_Crease_Markings", so no
///      crease lines exist to move — that is a separate item.
///
/// Everything is guarded by sanity ranges, so a scene that already matches
/// (or a scene this code does not recognise) is left untouched.
/// </summary>
[DefaultExecutionOrder(-100)]
public class RealGroundSize : MonoBehaviour
{
    // MCC Laws: pitch 22 yards = 20.12 m long, 10 ft = 3.05 m wide (Law 6);
    // stumps 28 in = 0.7112 m high (Law 8); boundary 65-90 yards
    // (59.44-82.29 m) from pitch centre (Law 19) — 70 m sits inside that.
    public const float RealPitchLength = 20.12f;
    public const float RealPitchWidth = 3.05f;
    public const float RealBoundaryRadius = 70f;
    public const float RealStumpHeight = 0.7112f;

    public static RealGroundSize Instance { get; private set; }

    /// <summary>Create (or reuse) the fixer. AddComponent runs Awake at once.</summary>
    public static RealGroundSize Ensure()
    {
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<RealGroundSize>();
        if (existing != null) { Instance = existing; return existing; }
        var go = new GameObject("RealGroundSize");
        return go.AddComponent<RealGroundSize>();
    }

    void Awake()
    {
        Instance = this;
        ApplyGroundSize();
    }

    void ApplyGroundSize()
    {
        // --- Locate the pitch ends (gameplay truth, not the FBX strip). ---
        GameObject strikerStumps = GameObject.Find("stumps batsman side")
            ?? GameObject.Find("StumpTarget");
        if (strikerStumps == null)
        {
            Log("ABORT: no striker's stumps found ('stumps batsman side' / 'StumpTarget'). Nothing changed.");
            return;
        }
        Vector3 strikerPos = Flat(strikerStumps.transform.position);
        Vector3 bowlerPos = Flat(FindBowlerPosition());
        Vector3 pitchDir = bowlerPos - strikerPos;
        if (pitchDir.sqrMagnitude < 0.01f)
        {
            Log("ABORT: bowler and striker's stumps coincide; cannot define a pitch axis. Nothing changed.");
            return;
        }
        pitchDir.Normalize();

        // --- 1. Bowler's-end stumps -> exactly 20.12 m from striker's stumps. ---
        GameObject bowlerStumps = GameObject.Find("Stumps baller side");
        Vector3 bowlerEndPos = strikerPos + pitchDir * RealPitchLength;
        Vector3 stumpDelta = Vector3.zero;
        if (bowlerStumps != null)
        {
            Vector3 oldPos = Flat(bowlerStumps.transform.position);
            float oldDistance = Vector3.Distance(oldPos, strikerPos);
            Log($"Stump separation before: {oldDistance:F2} m (real: {RealPitchLength:F2} m).");
            if (Mathf.Abs(oldDistance - RealPitchLength) < 0.5f)
            {
                Log("Bowler's-end stumps already 20.12 m away; not moved.");
                bowlerEndPos = oldPos;
            }
            else if (oldDistance > 5f && oldDistance < 25f)
            {
                stumpDelta = bowlerEndPos - oldPos;
                bowlerStumps.transform.position = new Vector3(
                    bowlerEndPos.x, bowlerStumps.transform.position.y, bowlerEndPos.z);
                Log($"Moved 'Stumps baller side' {oldPos} -> {bowlerEndPos} (delta {stumpDelta}).");
                CarryBailsWithStumps(oldPos, stumpDelta, bowlerStumps.transform);
            }
            else
            {
                Log($"SKIP stump move: separation {oldDistance:F2} m is outside the trusted 5-25 m range.");
                bowlerEndPos = oldPos;
            }
        }
        else
        {
            Log("SKIP stump move: 'Stumps baller side' not found; pitch centre falls back to the bowler's position.");
            bowlerEndPos = bowlerPos;
        }

        Vector3 pitchCentre = (strikerPos + bowlerEndPos) * 0.5f;
        pitchCentre.y = 0f;
        Log($"True pitch centre: {pitchCentre} (was: midpoint of bowler + misplaced scene batsman).");

        // --- 2. Non-striker's crease (CreaseTarget) -> bowler's end. ---
        MoveCreaseTarget(bowlerEndPos, pitchDir);

        // --- 3 + 4. Ground disc, boundary ring and pitch strip. ---
        ScaleGroundVisuals(pitchCentre, pitchDir);

        // --- 5. Visual stump height 1.65 m -> 0.7112 m, bails re-seated. ---
        FixStumpHeight(strikerStumps, "striker's");
        if (bowlerStumps != null) FixStumpHeight(bowlerStumps, "bowler's-end");

        Log($"DONE. Code boundary {RealBoundaryRadius:F0} m, pitch {RealPitchLength:F2} m x {RealPitchWidth:F2} m, " +
            $"pitch centre {pitchCentre}. Verify in Play mode: the grass disc and the boundary ring must reach " +
            $"70 m from the pitch centre, and the pitch strip must run stump to stump.");
    }

    // Moves any "bails" object sitting at the old bowler's end by the same
    // delta as the stumps. Bails parented under the stumps move on their own.
    void CarryBailsWithStumps(Vector3 oldStumpsPos, Vector3 delta, Transform stumpsTransform)
    {
        foreach (var t in FindObjectsByType<Transform>(FindObjectsInactive.Include))
        {
            if (t == null || t.name != "bails") continue;
            if (t.IsChildOf(stumpsTransform)) continue; // follows the parent
            Vector3 p = Flat(t.position);
            if (Vector3.Distance(p, oldStumpsPos) > 2f) continue;
            t.position += delta;
            Log($"Moved 'bails' at {p} by {delta} to follow the bowler's-end stumps.");
        }
    }

    // CreaseTarget is the non-striker's crease (BattingRunController clones the
    // non-striker there, and RunUpController uses it as the run-up target).
    // It belongs at the bowler's end, beside the stumps — not 1.68 m from the
    // striker's stumps where the scene puts it.
    void MoveCreaseTarget(Vector3 bowlerEndPos, Vector3 pitchDir)
    {
        var crease = GameObject.Find("CreaseTarget");
        if (crease == null)
        {
            Log("SKIP crease move: 'CreaseTarget' not found.");
            return;
        }
        Vector3 offSide = Vector3.Cross(Vector3.up, pitchDir).normalized;
        Vector3 target = bowlerEndPos + offSide * 2.5f;
        target.y = 0f;
        Vector3 old = crease.transform.position;
        if (Vector3.Distance(Flat(old), target) < 0.5f)
        {
            Log("CreaseTarget already at the bowler's end; not moved.");
            return;
        }
        crease.transform.position = target;
        Log($"Moved 'CreaseTarget' {old} -> {target} (bowler's end, 2.5 m off the stump line).");
    }

    // Finds the grass disc, the boundary ring and the pitch strip by their
    // measured world bounds (never by name alone — the FBX names are generic),
    // then scales / aligns them to the real sizes.
    void ScaleGroundVisuals(Vector3 pitchCentre, Vector3 pitchDir)
    {
        var stadium = GameObject.Find("Cricket stadium");
        if (stadium == null)
        {
            Log("SKIP ground visuals: 'Cricket stadium' root not found.");
            return;
        }
        var renderers = stadium.GetComponentsInChildren<MeshRenderer>(true);
        MeshRenderer ground = null, ring = null, strip = null;
        float groundRadius = 0f, ringRadius = 0f, stripPlan = 0f;
        foreach (var r in renderers)
        {
            if (r == null) continue;
            Bounds b = r.bounds;
            float plan = Mathf.Max(b.size.x, b.size.z);
            float height = b.size.y;
            if (height < 1f && plan > 60f && plan < 90f)
            {
                // Largest flat disc is the grass; the smaller one (64.75 m) is
                // the raised inner ring — left alone, logged below.
                if (ground == null || plan > groundRadius * 2f)
                {
                    ground = r;
                    groundRadius = plan / 2f;
                }
            }
            else if (height >= 1f && height < 6f && plan > 60f && plan < 90f)
            {
                if (ring == null || plan > ringRadius * 2f)
                {
                    ring = r;
                    ringRadius = plan / 2f;
                }
            }
            float mn = Mathf.Min(b.size.x, b.size.z);
            if (height < 1f && plan > 10f && plan < 25f && mn > 2.5f && mn < 8f)
            {
                if (strip == null || plan > stripPlan)
                {
                    strip = r;
                    stripPlan = plan;
                }
            }
        }

        if (ground != null)
        {
            Log($"Grass disc '{ground.name}': radius before {groundRadius:F2} m, centre {ground.bounds.center} (code boundary was 55 m, now {RealBoundaryRadius:F0} m).");
            ScalePlanAboutCentre(ground.transform, ground, pitchCentre, RealBoundaryRadius, groundRadius);
            Log($"Grass disc after: radius {LargestPlanRadius(ground):F2} m, centre {ground.bounds.center}.");
        }
        else
        {
            Log("SKIP grass disc: no flat 60-90 m mesh found under 'Cricket stadium'.");
        }

        if (ring != null)
        {
            Log($"Boundary ring '{ring.name}': radius before {ringRadius:F2} m (was 35.49 m in the FBX).");
            ScalePlanAboutCentre(ring.transform, ring, pitchCentre, RealBoundaryRadius, ringRadius);
            Log($"Boundary ring after: radius {LargestPlanRadius(ring):F2} m, centre {ring.bounds.center}.");
        }
        else
        {
            Log("SKIP boundary ring: no 60-90 m ring (1-6 m tall) found under 'Cricket stadium'.");
        }

        if (ground != null)
        {
            // The 64.75 m raised inner disc is deliberately NOT scaled: it is
            // a mowing-pattern ring, not the boundary. Flag it so it is not
            // mistaken for a remaining mismatch.
            Log("NOTE: the 64.75 m raised inner disc was left at its FBX size on purpose (mowing ring, not the boundary).");
        }

        if (strip != null)
            AlignPitchStrip(strip, pitchCentre, pitchDir);
        else
            Log("SKIP pitch strip: no flat 10-25 m x 2.5-8 m mesh found under 'Cricket stadium'.");
    }

    // Scales a flat mesh's plan axes so its plan radius becomes targetRadius,
    // then moves it so its centre sits on centre. Height axis is untouched.
    void ScalePlanAboutCentre(Transform t, MeshRenderer r, Vector3 centre, float targetRadius, float currentRadius)
    {
        if (currentRadius < 1f) return;
        float f = targetRadius / currentRadius;
        ScalePlanAxes(t, f);
        // Re-centre on the pitch centre (bounds-based, pivot-independent).
        Vector3 c = r.bounds.center;
        t.position += new Vector3(centre.x - c.x, 0f, centre.z - c.z);
    }

    // Multiplies the two local axes that lie in the world XZ plane by f,
    // leaving the height axis alone. The height axis is whichever local axis
    // points most vertically; the other two are plan. Works for the FBX
    // models' -90 deg X rotation (local Z is height there) as well as for
    // unrotated objects (local Y is height).
    void ScalePlanAxes(Transform t, float f)
    {
        Vector3 lx = t.TransformDirection(Vector3.right);
        Vector3 ly = t.TransformDirection(Vector3.up);
        Vector3 lz = t.TransformDirection(Vector3.forward);
        float hx = Mathf.Abs(Vector3.Dot(lx, Vector3.up));
        float hy = Mathf.Abs(Vector3.Dot(ly, Vector3.up));
        float hz = Mathf.Abs(Vector3.Dot(lz, Vector3.up));
        Vector3 s = t.localScale;
        if (hx >= hy && hx >= hz) { s.y *= f; s.z *= f; }      // local X is height
        else if (hy >= hx && hy >= hz) { s.x *= f; s.z *= f; } // local Y is height
        else { s.x *= f; s.y *= f; }                            // local Z is height
        t.localScale = s;
    }

    float LargestPlanRadius(MeshRenderer r)
    {
        return Mathf.Max(r.bounds.size.x, r.bounds.size.z) / 2f;
    }

    // Rotates the pitch strip onto the gameplay pitch axis and resizes it to
    // 20.12 m x 3.05 m, centred on the pitch centre.
    void AlignPitchStrip(MeshRenderer strip, Vector3 pitchCentre, Vector3 pitchDir)
    {
        Bounds b = strip.bounds;
        Log($"Pitch strip '{strip.name}' before: {Mathf.Max(b.size.x, b.size.z):F2} m x {Mathf.Min(b.size.x, b.size.z):F2} m " +
            $"at {b.center} (real: {RealPitchLength:F2} m x {RealPitchWidth:F2} m).");

        Vector3 longAxis = b.size.x >= b.size.z ? Vector3.right : Vector3.forward;
        float angle = Vector3.SignedAngle(longAxis, pitchDir, Vector3.up);
        if (Mathf.Abs(angle) > 0.5f)
            strip.transform.Rotate(Vector3.up, angle, Space.World);

        var mf = strip.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null)
        {
            Log("SKIP pitch strip resize: no MeshFilter/mesh on the strip.");
            return;
        }
        Vector3 localSize = mf.sharedMesh.bounds.size; // metres, mesh-local
        Vector3 s = strip.transform.localScale;
        // Length axis = largest local extent, width = middle, height = smallest.
        int lenAxis, widAxis;
        if (localSize.x >= localSize.y && localSize.x >= localSize.z)
        {
            lenAxis = 0;
            widAxis = localSize.y >= localSize.z ? 1 : 2;
        }
        else if (localSize.y >= localSize.x && localSize.y >= localSize.z)
        {
            lenAxis = 1;
            widAxis = localSize.x >= localSize.z ? 0 : 2;
        }
        else
        {
            lenAxis = 2;
            widAxis = localSize.x >= localSize.y ? 0 : 1;
        }
        float[] want = { 0f, 0f, 0f };
        want[lenAxis] = RealPitchLength / Mathf.Max(0.001f, localSize[lenAxis]);
        want[widAxis] = RealPitchWidth / Mathf.Max(0.001f, localSize[widAxis]);
        if (want[0] > 0f) s.x = want[0];
        if (want[1] > 0f) s.y = want[1];
        if (want[2] > 0f) s.z = want[2];
        strip.transform.localScale = s;

        // Centre on the pitch centre (bounds-based, pivot-independent).
        Vector3 c = strip.bounds.center;
        Vector3 desired = new Vector3(pitchCentre.x, 0.05f, pitchCentre.z);
        strip.transform.position += desired - c;

        Bounds after = strip.bounds;
        Log($"Pitch strip after: {Mathf.Max(after.size.x, after.size.z):F2} m x {Mathf.Min(after.size.x, after.size.z):F2} m " +
            $"at {after.center}. If the strip still looks off, the FBX strip itself needs an Editor fix.");
    }

    // Visual stump poles in the FBX are ~1.65 m tall; real stumps are 0.7112 m.
    // Scales the height axis only, then re-seats the base on the ground.
    void FixStumpHeight(GameObject stumps, string label)
    {
        var renderers = stumps.GetComponentsInChildren<MeshRenderer>(true);
        if (renderers == null || renderers.Length == 0)
        {
            Log($"SKIP {label} stump height: no renderer under '{stumps.name}'.");
            return;
        }
        Bounds combined = renderers[0].bounds;
        foreach (var r in renderers) combined.Encapsulate(r.bounds);
        float height = combined.size.y;
        if (height >= 0.6f && height <= 0.85f)
        {
            Log($"{label} stumps already {height:F2} m tall; not resized.");
            return;
        }
        if (height < 1f || height > 2.5f)
        {
            Log($"SKIP {label} stump height: measured {height:F2} m is outside the trusted 1.0-2.5 m range.");
            return;
        }
        Log($"{label} stumps before: {height:F2} m tall (real: {RealStumpHeight:F4} m).");
        Transform t = stumps.transform;
        Vector3 lx = t.TransformDirection(Vector3.right);
        Vector3 ly = t.TransformDirection(Vector3.up);
        Vector3 lz = t.TransformDirection(Vector3.forward);
        float hx = Mathf.Abs(Vector3.Dot(lx, Vector3.up));
        float hy = Mathf.Abs(Vector3.Dot(ly, Vector3.up));
        float hz = Mathf.Abs(Vector3.Dot(lz, Vector3.up));
        float f = RealStumpHeight / height;
        Vector3 s = t.localScale;
        if (hy >= hx && hy >= hz) s.y *= f;
        else if (hx >= hy && hx >= hz) s.x *= f;
        else s.z *= f;
        t.localScale = s;
        // Re-seat the base on the ground (bounds-based, pivot-independent).
        Bounds after = renderers[0].bounds;
        foreach (var r in renderers) after.Encapsulate(r.bounds);
        t.position += new Vector3(0f, 0.02f - after.min.y, 0f);
        Bounds finalBounds = renderers[0].bounds;
        foreach (var r in renderers) finalBounds.Encapsulate(r.bounds);
        Log($"{label} stumps after: {finalBounds.size.y:F2} m tall, base at y={finalBounds.min.y:F2} m.");
        ReseatBails(stumps.transform.position);
    }

    // Bails sit on top of the stumps (0.7112 m). After the stumps shrink from
    // 1.65 m, any bail still floating at ~1.6 m is lowered to 0.73 m.
    void ReseatBails(Vector3 stumpPos)
    {
        foreach (var t in FindObjectsByType<Transform>(FindObjectsInactive.Include))
        {
            if (t == null || t.name != "bails") continue;
            if (Vector3.Distance(Flat(t.position), Flat(stumpPos)) > 1.5f) continue;
            var r = t.GetComponentInChildren<MeshRenderer>(true);
            if (r == null) continue;
            float minY = r.bounds.min.y;
            if (minY > 0.6f && minY < 2f)
            {
                t.position += new Vector3(0f, 0.73f - minY, 0f);
                Log($"Re-seated 'bails' at {stumpPos} to y=0.73 m (was {minY:F2} m).");
            }
        }
    }

    Vector3 FindBowlerPosition()
    {
        var bm = FindAnyObjectByType<BowlingManager>();
        if (bm != null) return bm.transform.position;
        var go = GameObject.Find("Bowler");
        if (go != null) return go.transform.position;
        // Scene-measured fallback (SampleScene.unity): the bowler's position.
        Log("Bowler not found; using scene-measured fallback (2.23, 0, -6.93).");
        return new Vector3(2.23f, 0f, -6.93f);
    }

    static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v;
    }

    static void Log(string message)
    {
        Debug.Log($"[RealGroundSize] {message}");
    }
}
