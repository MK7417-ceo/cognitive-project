using UnityEngine;

/// <summary>
/// Item 3: the pitch/ground colliders in SampleScene are the stadium FBX
/// MeshColliders and they carry NO PhysicMaterial (m_Material is empty in
/// the scene file), so every bounce was averaged against Unity's default
/// material (bounciness 0) and flattened to ~0.3. This assigns one shared
/// runtime pitch material to every non-trigger MeshCollider in the scene,
/// once per session. The match ball also carries its own runtime material
/// with Maximum bounce combine (see BallHitPhysics.Awake), so the bounce
/// never depends on the stadium mesh alone. No scene file is changed;
/// this only runs in Play. Called from BallHitPhysics.Awake, before the
/// first ball can pitch, so no scene object or Editor step is needed.
/// </summary>
public static class PitchGroundPhysics
{
    static bool applied;

    public static void EnsureGroundMaterial()
    {
        if (applied) return;
        applied = true;

        var mat = new PhysicMaterial("PitchGround");
        mat.bounciness = 0.5f;
        mat.dynamicFriction = 0.45f;
        mat.staticFriction = 0.45f;
        mat.bounceCombine = PhysicMaterialCombine.Average;
        mat.frictionCombine = PhysicMaterialCombine.Average;

        int count = 0;
        foreach (var col in Object.FindObjectsByType<MeshCollider>(FindObjectsSortMode.None))
        {
            if (col == null || col.isTrigger) continue;
            col.material = mat;
            count++;
            Debug.Log($"PitchGroundPhysics: pitch material on '{col.gameObject.name}' (bounds {col.bounds.size}).");
        }
        Debug.Log($"PitchGroundPhysics: pitch/ground material applied to {count} MeshCollider(s).");
    }
}
