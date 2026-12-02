using UnityEngine;

/// <summary>
/// Item 9 — bowler's feet on the ground (y = 0), run-up and delivery.
///
/// Root cause (verified in main d79cc6a, from the scene + code, no Unity run):
///   * The scene Bowler root starts at y = 0 (SampleScene: 2.23363, 0, -6.93191).
///   * RunUpController and BowlingManager NEVER set Y: the run-up target is
///     built as (x, transform.position.y, z) and BeginRunUp teleports back to
///     the captured start position, so whatever Y offset the model carries is
///     preserved for the whole delivery.
///   * The bowling clips contain no root-position curves, so animation root
///     motion cannot lift the bowler either — the float is static, not a bob.
///   * The real offset lives in the FBX model itself: the bowler mesh / armature
///     sits a few cm above the root origin in model space, so the rendered
///     feet hover above the ground even though the root is at y = 0.
///     PlayerScaleNormalizer (PR #33) scales the root by 1.7 / 1.8 = 0.944 one
///     frame after Start but never re-grounds the root afterwards, so the
///     offset survives the scale fix.
///   * Item 6 (RealWorldPhysics, separate branch) only snaps the bowler root
///     to y = 0 ONCE at scene load (before the normalizer runs) and never
///     re-checks — it does not cover this. This script does not redo item 6;
///     it fixes the bowler-specific, post-scale, every-frame part.
///
/// How it works: for the first few frames it measures the bowler's real
/// lowest rendered point (world min-Y of every Renderer under the bowler
/// root, in LateUpdate so the Animator pose for the frame is applied) and
/// keeps the MINIMUM — the planted-foot frames give the true model offset,
/// flight-phase frames are larger and are filtered out by the minimum.
/// It then shifts the root once so that lowest point sits exactly at y = 0,
/// and holds the root at that calibrated height for the rest of the match:
/// any later code that lifts the bowler (teleports, run-up geometry) is
/// pulled back down the same frame. The root's Y is never animated by the
/// clips, so holding it cannot fight the run-up or delivery animation.
///
/// If the feet are already on the ground the measured offset is ~0 and the
/// script logs that and becomes a no-op guard. If no renderers are found it
/// disables itself and leaves the bowler untouched.
/// </summary>
public class BowlerGrounding : MonoBehaviour
{
    /// <summary>Ground plane height in the scene (pitch/ground sit at y = 0).</summary>
    public const float GroundY = 0f;

    /// <summary>Frames of measurement before the calibration locks in.</summary>
    const int CalibrationFrames = 10;

    /// <summary>Give up looking for renderers after this many frames.</summary>
    const int MaxSearchFrames = 60;

    /// <summary>Only log a re-grounding when the drift is at least this big.</summary>
    const float LogDriftThresholdM = 0.01f;

    /// <summary>Ignore corrections smaller than this (measurement noise).</summary>
    const float EpsilonM = 0.001f;

    bool calibrated;
    float groundRootY;
    float lowestSeen = float.MaxValue;
    int framesMeasured;
    int framesSearched;

    void LateUpdate()
    {
        if (!calibrated)
        {
            CalibrateStep();
            return;
        }

        // Hold the calibrated root height: the run-up, teleports and delivery
        // never animate root Y, so any drift here is a bug re-lifting him.
        Vector3 p = transform.position;
        float drift = p.y - groundRootY;
        if (Mathf.Abs(drift) > EpsilonM)
        {
            transform.position = new Vector3(p.x, groundRootY, p.z);
            if (Mathf.Abs(drift) >= LogDriftThresholdM)
                Debug.Log($"[BowlerGrounding] bowler root drifted {drift:F3} m off the ground; pulled back to y = {groundRootY:F3} m.");
        }
    }

    void CalibrateStep()
    {
        float lowest = MeasureLowestPointY();
        if (float.IsNaN(lowest))
        {
            framesSearched++;
            if (framesSearched >= MaxSearchFrames)
            {
                Debug.LogWarning("[BowlerGrounding] no renderers found under the bowler after 60 frames; grounding disabled, bowler left unchanged.");
                enabled = false;
            }
            return;
        }

        // Minimum over the window: planted-foot frames give the true model
        // offset; frames where both feet are airborne read higher.
        if (lowest < lowestSeen) lowestSeen = lowest;
        framesMeasured++;

        if (framesMeasured < CalibrationFrames) return;

        // Shift the root so the lowest rendered point lands exactly on y = 0.
        groundRootY = transform.position.y - lowestSeen;
        if (Mathf.Abs(lowestSeen) > EpsilonM)
        {
            Vector3 p = transform.position;
            transform.position = new Vector3(p.x, groundRootY, p.z);
        }

        calibrated = true;
        Debug.Log($"[BowlerGrounding] calibrated over {framesMeasured} frames: feet were {lowestSeen:F3} m off the ground; root Y set to {groundRootY:F3} m (feet now at y = 0).");
    }

    /// <summary>
    /// Lowest world-Y point of the bowler's rendered body this frame, or NaN
    /// when no usable renderer exists yet. Only renderers count: colliders
    /// (item 6's body capsule) and spawn-point transforms are excluded, so
    /// the measurement is the visible feet, not a physics shape.
    /// </summary>
    float MeasureLowestPointY()
    {
        var renderers = GetComponentsInChildren<Renderer>(true);
        float lowest = float.MaxValue;
        bool any = false;

        foreach (var r in renderers)
        {
            if (r == null || !r.enabled) continue;
            Bounds b = r.bounds;
            if (b.size == Vector3.zero) continue;
            if (b.min.y < lowest) lowest = b.min.y;
            any = true;
        }

        return any ? lowest : float.NaN;
    }
}
