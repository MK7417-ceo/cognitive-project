using UnityEngine;

/// <summary>
/// Item 6 — real-world physics on every object.
///
/// Real cricket entities, real numbers (Laws of Cricket + measured values):
///   ball   0.156 kg, 0.072 m diameter (verified in the ball prefab)
///   bat    ~1.18 kg, 0.965 m max length (Law 5; real bats weigh 1.1-1.4 kg)
///   stump  ~0.30 kg each (0.7112 m of willow, 0.035-0.038 m diameter,
///          willow density ~450 kg/m3 -> ~0.25-0.35 kg)
///   bail   ~0.05 kg each
///   player ~70 kg, ~1.7 m tall (average adult male cricketer)
///   gravity -9.81 m/s2 (ProjectSettings/DynamicsManager.asset)
///
/// What this does at runtime (no scene-file edits):
///   1. Every human actor gets ONE solid body capsule + a kinematic
///      Rigidbody, so the ball can physically hit a player instead of
///      passing straight through them. The bowler template prefab ships
///      with zero colliders, and HumanCricketActor used to disable every
///      collider on its clones — fielders, keeper and umpires were ghosts.
///      Players stay kinematic on purpose: they are animation-driven, and
///      a kinematic body is solid to the (dynamic) ball while its animated
///      movement is never blocked by physics. Two kinematic bodies still
///      pass through each other, so run-up separation stays item 2's job.
///   2. A one-time ground check raycasts down at five points (both ends of
///      the pitch, the middle, and two outfield spots) and logs whether a
///      ground collider really sits at y = 0. If one is missing it logs the
///      exact Editor step instead of silently letting objects sink.
///   3. A one-line audit summary (gravity, ball mass/diameter) in the
///      Console, so a Play test can confirm the physics baseline at a glance.
/// </summary>
public static class RealWorldPhysics
{
    public const float RealBallMassKg = 0.156f;
    public const float RealBallDiameterM = 0.072f;
    public const float RealBatMassKg = 1.18f;
    public const float RealBatLengthM = 0.965f;
    public const float RealStumpMassKg = 0.30f;
    public const float RealBailMassKg = 0.05f;
    public const float RealPlayerMassKg = 70f;
    public const float RealPlayerHeightM = 1.7f;
    public const float RealPlayerRadiusM = 0.22f;
    public const float RealGravity = 9.81f;

    static bool auditDone;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void AuditScenePhysics()
    {
        if (auditDone) return;
        auditDone = true;

        // Scene actors that HumanCricketActor never touches: the bowler
        // himself, the non-striker, and the scene batsman (item 5 removes
        // the batsman on its branch; the null check makes this a no-op there).
        EnsureBodyCollider(GameObject.Find("Bowler"), "Bowler");
        EnsureBodyCollider(GameObject.Find("NonStrikerBatter"), "NonStriker");
        var batsman = Object.FindAnyObjectByType<PlayerMovement>(FindObjectsInactive.Include);
        if (batsman != null) EnsureBodyCollider(batsman.gameObject, "Batsman");

        CheckGroundColliders();
        LogAuditSummary();
    }

    /// <summary>
    /// Gives a human actor one solid body capsule (1.7 m tall, 0.22 m radius,
    /// base at the ground) plus a kinematic Rigidbody, and snaps its feet to
    /// the ground (y = 0). Idempotent: safe to call twice, and a no-op for a
    /// null actor. Callers: HumanCricketActor.Create and AuditScenePhysics.
    /// </summary>
    public static void EnsureBodyCollider(GameObject actor, string role)
    {
        if (actor == null) return;

        // Feet on the ground: every cricket actor stands on the ground plane.
        Vector3 pos = actor.transform.position;
        if (Mathf.Abs(pos.y) > 0.001f)
        {
            Debug.Log($"[RealPhysics] {role}: feet were {pos.y:F2} m off the ground; snapped to y = 0.");
            actor.transform.position = new Vector3(pos.x, 0f, pos.z);
        }

        var rb = actor.GetComponent<Rigidbody>();
        if (rb == null) rb = actor.AddComponent<Rigidbody>();
        rb.mass = RealPlayerMassKg;
        rb.isKinematic = true;   // animation-driven: solid to the ball, never pushed by physics
        rb.useGravity = false;
        rb.detectCollisions = true;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        var capsule = actor.GetComponent<CapsuleCollider>();
        if (capsule == null)
        {
            capsule = actor.AddComponent<CapsuleCollider>();
        }
        capsule.height = RealPlayerHeightM;
        capsule.radius = RealPlayerRadiusM;
        capsule.center = new Vector3(0f, RealPlayerHeightM * 0.5f, 0f);
        capsule.direction = 1; // Y axis
        capsule.isTrigger = false;

        Debug.Log($"[RealPhysics] {role}: body capsule {RealPlayerHeightM:F2} m x {RealPlayerRadiusM:F2} m, mass {RealPlayerMassKg:F0} kg, feet at y = 0.");
    }

    /// <summary>
    /// Raycasts down at five points and confirms a ground collider sits at
    /// y = 0 under each. The stadium FBX ships with MeshColliders but no
    /// physics material (item 3) and no generated colliders on import, so a
    /// missing ground collider would let the ball and stumps fall through
    /// the world — this check makes that visible instead of silent.
    /// </summary>
    static void CheckGroundColliders()
    {
        Vector3[] samplePoints =
        {
            new Vector3(-2.36f, 0f, 0.02f),  // striker's stumps
            new Vector3(2.23f, 0f, -6.93f),  // bowler's mark
            new Vector3(0f, 0f, -3.4f),      // middle of the pitch
            new Vector3(20f, 0f, 10f),       // outfield, off side
            new Vector3(-20f, 0f, -15f),     // outfield, leg side
        };

        foreach (Vector3 p in samplePoints)
        {
            if (Physics.Raycast(new Vector3(p.x, 10f, p.z), Vector3.down, out RaycastHit hit, 20f))
            {
                if (Mathf.Abs(hit.point.y) > 0.05f)
                    Debug.LogWarning($"[RealPhysics] Ground under ({p.x:F1}, {p.z:F1}) is at y = {hit.point.y:F2} m, not 0 — objects will float or sink there. Hit: {hit.collider.gameObject.name}.");
                else
                    Debug.Log($"[RealPhysics] Ground OK under ({p.x:F1}, {p.z:F1}): {hit.collider.gameObject.name} at y = {hit.point.y:F2} m.");
            }
            else
            {
                Debug.LogWarning($"[RealPhysics] NO ground collider under ({p.x:F1}, {p.z:F1}) — the ball and stumps can fall through the world there. Editor fix: add a MeshCollider to the stadium ground mesh (or enable 'Generate Colliders' on the stadium FBX import) and re-check.");
            }
        }
    }

    static void LogAuditSummary()
    {
        float g = Physics.gravity.y;
        if (Mathf.Abs(g + RealGravity) > 0.05f)
            Debug.LogWarning($"[RealPhysics] Gravity is {g:F2} m/s2, expected -{RealGravity:F2} — check ProjectSettings > Physics.");
        else
            Debug.Log($"[RealPhysics] Gravity OK: {g:F2} m/s2.");

        var ballPrefabRb = Object.FindAnyObjectByType<BallHitPhysics>(FindObjectsInactive.Include);
        if (ballPrefabRb != null)
        {
            var ballRb = ballPrefabRb.GetComponent<Rigidbody>();
            if (ballRb != null)
                Debug.Log($"[RealPhysics] Ball OK: mass {ballRb.mass:F3} kg (real {RealBallMassKg:F3}), diameter {RealBallDiameterM:F3} m, gravity {(ballRb.useGravity ? "on" : "OFF — fix!")}, collision {(ballRb.collisionDetectionMode == CollisionDetectionMode.Continuous || ballRb.collisionDetectionMode == CollisionDetectionMode.ContinuousDynamic ? "continuous" : "discrete — fast balls can tunnel")}.");
        }
    }
}
