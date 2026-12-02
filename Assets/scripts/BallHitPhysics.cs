using UnityEngine;

/// <summary>
/// Lives on every bowled ball (added at runtime). Handles the two real-cricket
/// moments the user asked for:
///   1. Ball hits the stumps -> bails fly (BOWLED!), ball deflects off physically.
///   2. Bat hits the ball   -> REAL physics from the actual contact (Phase 1):
///      the ball keeps its own Rigidbody and bounces off the solid bat blade
///      using the bat's velocity at the contact point, the bat-face normal,
///      and a sweet-spot restitution, so direction, loft and speed all come
///      from the swing itself. No replacement ball, no teleported shot.
/// A struck ball therefore keeps flying on the same Rigidbody, so nothing
/// scripted interferes with its flight to the boundary.
/// </summary>
public class BallHitPhysics : MonoBehaviour
{
    public enum BallState { Flying, Hit, Dead }

    public BallState State { get; private set; } = BallState.Flying;

    /// <summary>
    /// Law 33 (Caught): a catch is only a dismissal when the ball was hit
    /// by the VR player's bat and has NOT bounced since that hit. A ball
    /// still in its original delivery (State == Flying, never touched the
    /// bat) that the keeper gathers is a dot ball, never a caught out --
    /// even though the keeper physically holds it. Capture this BEFORE
    /// MarkCaught(), because MarkCaught() sets State to Dead.
    /// </summary>
    public bool WouldBeCaughtOut => State == BallState.Hit && bounces == 0;
    public bool CanCallRun => State == BallState.Hit && !boundaryResolved && !outcomeRecorded;

    /// <summary>
    /// True once the bat has touched this ball - a real hit OR a defensive
    /// block. Used by MatchAnalytics for the Hand-Eye skill (% of swings
    /// with contact). A still bat (leave / miss) never sets this.
    /// </summary>
    public bool TouchedBat => touchedBat;

    /// <summary>True once this hit ball has crossed the boundary.</summary>
    public bool IsBoundaryResolved { get { return boundaryResolved; } }

    // Real-world tuning.
    const float BallMass = 0.156f;          // kg, real cricket ball
    const float BallRadius = 0.036f;        // m, real cricket ball (0.072 m diameter)
    const float HitTransfer = 1.35f;        // bat speed -> ball speed multiplier
    const float MaxExitSpeed = 42f;         // m/s (~151 km/h, elite six)
    const float MinExitSpeed = 8f;

    // In-flight aero (real cricket ball, sea level). Drag uses the standard
    // Cd 0.31. Magnus uses the physically-derived constant k ~ 4.5e-5:
    // at 160 rad/s backspin and 35 m/s that is ~1.5 m/s^2 of drift, like a
    // real swinging ball. WCC2's BallController uses 0.00045, ~10x too
    // strong (it would bend the ball ~15 m/s^2), so it is NOT reused here.
    const float AirDensity = 1.225f;        // kg/m^3
    const float DragCoefficient = 0.31f;
    const float MagnusCoefficient = 4.5e-5f;

    Rigidbody rb;
    Collider ballCollider;
    Vector3 lastVelocity;   // pre-collision velocity, for the mid-pitch wall fix
    bool deliverySpinApplied;
    int bounces;
    bool boundaryResolved;
    bool hasPitched;   // first ground contact: apply delivery-type pitch behaviour
    float lifeTimer;
    float staleTimer;  // flying ball that has stopped moving / rolled away
    float lastBatContactTime = -10f;
    const float BatContactCooldown = 0.25f; // one contact = one shot, not many
    bool outcomeRecorded;
    bool adjudicatedWide;
    bool touchedBat;
    /// <summary>
    /// MCC Law 32.1.2: if the ball has been in contact with any OTHER player
    /// or an umpire before striking the wicket, the striker is NOT out
    /// Bowled. Set on collision with a fielder, the keeper, the non-striker
    /// or an umpire (see IsOtherPlayer). Contact with the striker's own bat
    /// or person does NOT prevent a bowled dismissal — Law 32.1.1, "played
    /// on" — so touchedBat is deliberately NOT checked in OnBowled.
    /// </summary>
    bool touchedOtherPlayer;
    public bool TouchedOtherPlayer => touchedOtherPlayer;
    Vector3 pitchPoint;

    public BowlingManager DeliveringBowler { get; set; }

    void Awake()
    {
        rb = GetComponent<Rigidbody>();

        // Real ground bounce (item 3): the stadium FBX MeshColliders carry
        // NO PhysicMaterial, so the ball's 0.6 bounciness was averaged
        // against Unity's default material (bounciness 0) and every bounce
        // flattened to ~0.3. A runtime material with Maximum bounce combine
        // makes the bounce NOT depend on the stadium mesh having a material.
        ballCollider = GetComponent<Collider>();
        if (ballCollider != null)
        {
            var mat = new PhysicMaterial("BallGroundBounce");
            mat.bounciness = 0.75f;
            mat.dynamicFriction = 0.4f;
            mat.staticFriction = 0.4f;
            mat.bounceCombine = PhysicMaterialCombine.Maximum;
            mat.frictionCombine = PhysicMaterialCombine.Average;
            ballCollider.material = mat;
        }

        // Anti-sink / anti-tunnel: a 35 m/s ball moves ~0.7 m per fixed
        // step against a 0.072 m ball and a thin ground mesh, so discrete
        // collision could let it sink through. ContinuousDynamic + correct
        // mass keep it on the surface.
        if (rb != null)
        {
            rb.mass = BallMass;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
        }

        // Give the pitch/ground colliders a real material too (once per
        // session). Runs before the first ball can pitch.
        PitchGroundPhysics.EnsureGroundMaterial();
    }

    void FixedUpdate()
    {
        if (rb != null && !rb.isKinematic)
            lastVelocity = rb.linearVelocity;

        // In-flight physics, delivery only: real drag + Magnus drift, and
        // the spin the delivery type implies (the scene's variation
        // spinTorque values are all zero, so without this the ball would
        // carry no spin at all and spin/seam could never act on it).
        if (State == BallState.Flying && rb != null && !rb.isKinematic)
        {
            EnsureDeliverySpin();
            ApplyFlightAero();
        }
    }

    /// <summary>
    /// The delivery type IS the spin specification (BallFlightData.spinKind);
    /// the scene never fills in a spin torque, so a ball launched with zero
    /// angular velocity would never turn or drift. Give it the spin its
    /// delivery implies, once, before the first pitch. Rates are chosen so
    /// the pitch slip model reproduces the old fixed turn (2.4 / 2.6 m/s):
    /// turn = grip * BallRadius * spinRateAboutForward, so
    /// spinRate = turn / (grip * BallRadius). Backspin is about the
    /// negative lateral axis (top of the ball moving against travel),
    /// which is what gives a real ball its lift.
    /// </summary>
    void EnsureDeliverySpin()
    {
        if (deliverySpinApplied || hasPitched) return;
        var flight = GetComponent<BallFlightData>();
        if (flight == null) return;
        if (rb.angularVelocity.sqrMagnitude > 1f) return; // real torque already set

        Vector3 forward = flight.deliveryDirection;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.01f)
        {
            Vector3 flat = rb.linearVelocity; flat.y = 0f;
            if (flat.sqrMagnitude < 0.01f) return;
            forward = flat.normalized;
        }
        else forward.Normalize();
        Vector3 lateral = Vector3.Cross(Vector3.up, forward).normalized;

        PitchParameters(flight.spinKind, flight.isLeftArm,
            out _, out _, out float grip, out _, out float turn);
        // Spin about the travel axis: its contact-patch slip is sideways,
        // which is what turns the ball after pitching. Sign follows the
        // old fixed-turn convention (off-spin RA -2.4, leg-spin RA +2.6,
        // googly opposite, mirrored for left arm).
        float forwardSpin = grip > 0.01f ? -turn / (grip * BallRadius) : 0f;

        Vector3 spin;
        switch (flight.spinKind)
        {
            case BallFlightData.SpinKind.OffSpin:
                spin = forward * forwardSpin - lateral * 40f + Vector3.up * 60f;
                break;
            case BallFlightData.SpinKind.LegSpin:
                spin = forward * forwardSpin - lateral * 40f - Vector3.up * 60f;
                break;
            case BallFlightData.SpinKind.Googly:
                spin = forward * forwardSpin - lateral * 40f + Vector3.up * 60f;
                break;
            case BallFlightData.SpinKind.Bouncer:
                spin = -lateral * 180f;
                break;
            case BallFlightData.SpinKind.Yorker:
                spin = -lateral * 120f;
                break;
            default: // Fast: upright seam, backspin.
                spin = -lateral * 160f;
                break;
        }

        rb.angularVelocity = spin;
        deliverySpinApplied = true;
    }

    /// <summary>
    /// Drag + Magnus in flight. Skipped when the WCC2 BallController on
    /// this ball is already doing aero (standalone AIBowler path), so the
    /// forces are never applied twice to the same ball.
    /// </summary>
    void ApplyFlightAero()
    {
        var wcc = GetComponent<WCC2.Core.BallController>();
        if (wcc != null && (wcc.Phase == WCC2.Core.BallPhase.FlightToPitch ||
                             wcc.Phase == WCC2.Core.BallPhase.PostPitchFlight))
            return;

        Vector3 v = rb.linearVelocity;
        float speed = v.magnitude;
        if (speed < 0.5f) return;

        // Drag: F = -0.5 * Cd * rho * A * |v| * v.
        float area = Mathf.PI * BallRadius * BallRadius;
        Vector3 drag = -0.5f * DragCoefficient * AirDensity * area * speed * v;
        rb.AddForce(drag, ForceMode.Force);

        // Magnus: F = k * (omega x v). Gives swing/drift from the spin.
        Vector3 magnus = MagnusCoefficient * Vector3.Cross(rb.angularVelocity, v);
        rb.AddForce(magnus, ForceMode.Force);
    }

    /// <summary>
    /// Pitch parameters per delivery type. Restitution makes the bounce
    /// height depend on the incoming speed (real physics, not a fixed
    /// kick): a fast ball arriving at -6 m/s vertical bounces back at
    /// ~+3.3 m/s and reaches the batsman around knee height. Retention is
    /// how much pace survives the pitch (fast skids, spin grips). Grip is
    /// how much of the contact-patch slip friction converts into turn /
    /// pace change. Seam is the random seam deviation for fast balls.
    /// Turn is the old fixed lateral turn (m/s) the slip model must
    /// reproduce; ApplyPitchBehaviour itself never adds it directly.
    /// </summary>
    static void PitchParameters(BallFlightData.SpinKind kind, bool leftArm,
        out float restitution, out float retention, out float grip,
        out float seamDegrees, out float turn)
    {
        restitution = 0.55f; retention = 0.94f; grip = 0.25f; seamDegrees = 3.0f; turn = 0f;
        switch (kind)
        {
            case BallFlightData.SpinKind.OffSpin:
                restitution = 0.60f; retention = 0.85f; grip = 0.60f; seamDegrees = 0f;
                turn = leftArm ? 2.4f : -2.4f;
                break;
            case BallFlightData.SpinKind.LegSpin:
                restitution = 0.60f; retention = 0.85f; grip = 0.60f; seamDegrees = 0f;
                turn = leftArm ? -2.6f : 2.6f;
                break;
            case BallFlightData.SpinKind.Googly:
                restitution = 0.60f; retention = 0.85f; grip = 0.60f; seamDegrees = 0f;
                turn = leftArm ? 2.6f : -2.6f;
                break;
            case BallFlightData.SpinKind.Bouncer:
                restitution = 0.68f; retention = 0.92f; grip = 0.30f; seamDegrees = 0f;
                break;
            case BallFlightData.SpinKind.Yorker:
                restitution = 0.45f; retention = 0.90f; grip = 0.30f; seamDegrees = 0f;
                break;
        }
    }

    void OnDestroy()
    {
        // A delivery or struck ball that reaches the end of its lifetime
        // without a boundary or dismissal completes the delivery. A struck
        // ball's original scripted object is set Dead before it is replaced.
        if (State == BallState.Flying || State == BallState.Hit)
            Resolve(CricketMatchManager.DeliveryResult.Dot);
        BallThrower.ReleaseMatchBall(gameObject);
    }

    void OnTriggerEnter(Collider other)
    {
        if (rb == null) return;
        if (State != BallState.Flying && State != BallState.Hit) return;

        // 1) Wicket zone -> bowled. A ball the batsman hit that comes back
        // onto his own stumps is still bowled (Law 32.1.1, "played on"), so
        // the Hit state is allowed here too — only a Dead ball is ignored.
        var zone = other.GetComponent<WicketZone>();
        if (zone == null) zone = other.GetComponentInParent<WicketZone>();
        if (zone != null)
        {
            OnBowled();
            return;
        }

        if (State != BallState.Flying) return;

        // 2) Bat trigger fallback (only if some bat collider is still a
        // trigger in a scene). The solid-collider path in OnCollisionEnter
        // below is the real Phase 1 path; this keeps old setups working.
        var tracker = other.GetComponent<BatSwingTracker>();
        if (tracker == null) tracker = other.GetComponentInParent<BatSwingTracker>();
        if (tracker != null)
        {
            Vector3 toBall = (transform.position - tracker.transform.position);
            Vector3 normal = toBall.sqrMagnitude > 0.01f ? toBall.normalized : Vector3.up;
            HandleBatContact(tracker, transform.position, normal);
        }
    }

    void OnCollisionEnter(Collision collision)
    {
        // MCC Law 32.1.2: note contact with any other player or an umpire.
        // A later wicket hit on this delivery is then NOT a bowled dismissal.
        // (Checked first; the striker's own bat/body is not an "other
        // player" — see IsOtherPlayer.)
        if (State == BallState.Flying && !touchedOtherPlayer && collision.contactCount > 0)
            touchedOtherPlayer = IsOtherPlayer(collision.gameObject);

        // Phase 1: solid bat contact FIRST, before pitch/stump logic.
        // This is the real-world bat: direction and speed come from the
        // contact point, the bat face, and the bat's velocity there.
        if (State == BallState.Flying && collision.contactCount > 0)
        {
            var batTracker = collision.gameObject.GetComponentInParent<BatSwingTracker>();
            if (batTracker != null)
            {
                var cp = collision.GetContact(0);
                HandleBatContact(batTracker, cp.point, cp.normal);
                if (State != BallState.Flying) return; // hit or blocked, done
                // If the bat was still, fall through: ball passes (leave/miss).
            }
        }

        // WALL FIX: a delivery was hitting something in mid-pitch (a
        // humanoid, a panel, a sightscreen, a stands mesh wall) and
        // bouncing back before it ever reached the batsman. A delivery
        // must ONLY be stopped by: bat, stumps, or the ground. Any other
        // solid hit while Flying is NOT a wall - restore the pre-collision
        // velocity and ignore that collider for this ball, so the ball
        // reaches the batsman. This does NOT affect Hit balls: fielding /
        // catching after a shot still works normally.
        if (State == BallState.Flying && collision.contactCount > 0)
        {
            // Stumps are NOT a wall: a solid stump hit below is bowled,
            // so never ignore it here.
            var solidStumps = collision.gameObject.GetComponentInParent<StumpsPhysics>();
            bool isGround = false;
            foreach (var cp in collision.contacts)
                if (cp.normal.y > 0.5f) { isGround = true; break; }
            if (!isGround && solidStumps == null)
            {
                var otherCol = collision.collider;
                if (otherCol != null && ballCollider != null)
                    Physics.IgnoreCollision(ballCollider, otherCol, true);
                if (rb != null && lastVelocity.sqrMagnitude > 0.01f)
                    rb.linearVelocity = lastVelocity;
                Debug.Log($"BallHitPhysics: ignored non-pitch obstacle '{collision.gameObject.name}' mid-flight, ball continues to batsman.");
                return;
            }
        }

        // First pitch: react like the real delivery type (fast skids, spin
        // turns, bouncer climbs, yorker stays low). The bounce is derived
        // from the impact itself (restitution + slip friction), so a faster
        // ball bounces higher and a spinner really turns off its spin.
        if (State == BallState.Flying && !hasPitched)
        {
            foreach (var cp in collision.contacts)
            {
                if (cp.normal.y > 0.5f)
                {
                    hasPitched = true;
                    pitchPoint = cp.point;
                    CricketAudioSystem.Instance?.PlayPitchBounce(cp.point);
                    ApplyPitchBehaviour(cp.normal);
                    break;
                }
            }
        }

        // Direct solid hit on a stump also counts as bowled.
        if (State == BallState.Flying)
        {
            var stumps = collision.gameObject.GetComponentInParent<StumpsPhysics>();
            if (stumps != null)
            {
                OnBowled();
                return;
            }
        }

        // LBW check (MCC Law 36): strikes batter pad/body without hitting bat
        if (State == BallState.Flying && !touchedBat && collision.contactCount > 0)
        {
            var batsman = collision.gameObject.GetComponentInParent<PlayerMovement>();
            if (batsman != null && hasPitched)
            {
                var cp = collision.GetContact(0);
                var match = CricketMatchManager.Instance;
                Vector3 stumpPos = match != null && match.Stumps != null ? match.Stumps.transform.position : batsman.transform.position + Vector3.back * 1.2f;
                var lbw = MCCLawsManager.Instance != null ? MCCLawsManager.Instance.EvaluateLBW(pitchPoint, cp.point, rb.linearVelocity, stumpPos, false) : default;
                if (lbw.isOut)
                {
                    CricketBroadcastHUD.Instance?.ShowHawkEyeLBW(lbw);
                    State = BallState.Dead;
                    Resolve(CricketMatchManager.DeliveryResult.Wicket);
                    CricketAudioSystem.Instance?.PlayCrowdCheer(0.9f);
                    return;
                }
            }
        }

        // Count ground bounces for FOUR vs SIX.
        if (State == BallState.Hit && !boundaryResolved)
        {
            foreach (var cp in collision.contacts)
            {
                if (cp.normal.y > 0.5f) { bounces++; break; }
            }
        }
    }

    // ---------------- PITCH BEHAVIOUR ----------------
    // Different deliveries react differently off the pitch, like real cricket.
    // The delivery type was tagged at spawn by BowlingManager (BallFlightData).
    // This is derived from the impact itself, not a fixed velocity kick:
    //   - Bounce height = incoming normal speed x restitution (a faster ball
    //     bounces higher; a yorker stays low, a bouncer climbs).
    //   - Pace after pitching = tangential speed x retention (fast skids
    //     through, spin grips and slows).
    //   - Turn = friction opposing the contact-patch slip. The patch moves
    //     with the centre plus the spin (omega x r), so spin about the
    //     travel axis slips sideways and friction turns the ball that way
    //     (real turn), while side-spin changes the pace. No spin on the
    //     ball means no turn, which is why EnsureDeliverySpin gives every
    //     delivery the spin its type implies.
    //   - Seam: a fast ball landing on its seam jags a few degrees.
    // Later bounces (after a hit) are pure PhysicMaterial physics.
    void ApplyPitchBehaviour(Vector3 contactNormal)
    {
        if (rb == null) return;

        Vector3 normal = contactNormal.sqrMagnitude > 0.01f
            ? contactNormal.normalized : Vector3.up;
        Vector3 v = rb.linearVelocity;
        var flight = GetComponent<BallFlightData>();

        PitchParameters(flight != null ? flight.spinKind : BallFlightData.SpinKind.Fast,
            flight != null && flight.isLeftArm,
            out float restitution, out float retention, out float grip,
            out float seamDegrees, out _);

        // Split the incoming velocity at the contact normal.
        float vN = Vector3.Dot(v, normal);
        Vector3 vT = v - normal * vN;

        // Contact-patch slip, split into along-travel and across-travel.
        // Across-travel slip is what turns the ball; along-travel slip
        // only nudges the pace.
        Vector3 slip = Vector3.Cross(rb.angularVelocity, -normal * BallRadius);
        Vector3 slipT = slip - normal * Vector3.Dot(slip, normal);
        Vector3 flatV = vT; flatV.y = 0f;
        Vector3 fwd = flatV.sqrMagnitude > 0.01f ? flatV.normalized
            : (flight != null ? flight.deliveryDirection : Vector3.forward);
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward;
        fwd.Normalize();
        Vector3 latAxis = Vector3.Cross(normal, fwd).normalized;
        float slipLat = Vector3.Dot(slipT, latAxis);
        float slipFwd = Vector3.Dot(slipT, fwd);

        float outVn = -vN * restitution;
        Vector3 outVt = vT * retention;
        outVt -= latAxis * (slipLat * grip);
        outVt -= fwd * (slipFwd * grip * 0.5f);

        // Seam deviation for fast deliveries.
        if (seamDegrees > 0f)
        {
            float dev = Random.Range(-seamDegrees, seamDegrees);
            outVt = Quaternion.AngleAxis(dev, normal) * outVt;
        }

        rb.linearVelocity = outVt + normal * outVn;

        // Friction also takes spin off the ball.
        rb.angularVelocity *= 1f - 0.25f * grip;

        Debug.Log($"BallHitPhysics: pitched as {(flight != null ? flight.spinKind.ToString() : "Fast?")} (leftArm={(flight != null && flight.isLeftArm)}) " +
            $"in {v.magnitude:F1} m/s (vn {vN:F1}) -> out {rb.linearVelocity.magnitude:F1} m/s (vn {outVn:F1}), restitution {restitution:F2}, grip {grip:F2}");
    }

    // Called by the wicket-keeper on a catch.
    public bool MarkCaught()
    {
        bool caughtInAir = State == BallState.Hit && bounces == 0;
        bool runOut = !caughtInAir && State == BallState.Hit &&
            CricketMatchManager.Instance != null && CricketMatchManager.Instance.IsRunInProgress;
        State = BallState.Dead;
        if (rb != null)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.isKinematic = true;
        }
        lifeTimer = 2f;
        Resolve(caughtInAir
            ? CricketMatchManager.DeliveryResult.Wicket
            : runOut
                ? CricketMatchManager.DeliveryResult.RunOut
                : CricketMatchManager.DeliveryResult.Dot);
        return runOut;
    }

    // ---------------- BOWLED ----------------

    /// <summary>
    /// Law 32.1.2 "any other player or an umpire": a fielder, the keeper,
    /// the non-striker, or an umpire. The striker himself is excluded
    /// (Law 32.1.1: his bat/person does not save him), and the bowler is
    /// excluded on purpose — the ball spawns at his hand and could brush
    /// his own collider at release, which would wrongly cancel every bowled
    /// dismissal. Fielder/keeper/umpire colliders are disabled in this build
    /// (HumanCricketActor), so those branches are future-proofing for when
    /// their colliders are enabled; the non-striker branch is live now.
    /// </summary>
    static bool IsOtherPlayer(GameObject go)
    {
        if (go == null) return false;
        if (go.GetComponentInParent<DynamicFielder>() != null) return true;
        if (go.GetComponentInParent<WicketKeeper>() != null) return true;
        var pm = go.GetComponentInParent<PlayerMovement>();
        if (pm != null && pm.gameObject.name.Contains("NonStriker")) return true;
        Transform t = go.transform;
        while (t != null)
        {
            if (t.name.StartsWith("Umpire_")) return true;
            t = t.parent;
        }
        return false;
    }

    /// <summary>
    /// Second bowled-detection path (item 4): called by StumpHitDetector
    /// when the ball physically strikes a solid stump. The trigger zone is
    /// the primary path, but a fast ball can in principle reach a stump
    /// without the trigger firing, so the solid hit resolves the dismissal
    /// too. Safe to call twice: OnBowled no-ops once the ball is Dead.
    /// </summary>
    public void TryBowledFromStumpHit(Vector3 hitPoint, Vector3 hitVelocity)
    {
        if (State != BallState.Flying && State != BallState.Hit) return;
        OnBowled(hitPoint);
    }

    void OnBowled()
    {
        OnBowled(transform.position);
    }

    void OnBowled(Vector3 hitPoint)
    {
        if (State != BallState.Flying && State != BallState.Hit) return;

        // MCC Law 32.1.2: the ball touched another player or an umpire
        // before the wicket — NOT out Bowled. Leave the ball live: it
        // deflects off the solid stumps and the delivery resolves as a dot
        // when it settles. The stumps stay standing (StumpHitDetector
        // applies the same rule), so there is no fall without an OUT.
        // (Bat/person contact does NOT save the batsman — Law 32.1.1,
        // "played on" — so touchedBat is deliberately not checked here.)
        if (touchedOtherPlayer)
        {
            Debug.Log("BallHitPhysics: wicket hit after contact with another player/umpire — NOT bowled (Law 32.1.2).");
            return;
        }

        State = BallState.Dead;
        Resolve(CricketMatchManager.DeliveryResult.Wicket);
        Vector3 incoming = rb.linearVelocity;

        var stumps = FindAnyObjectByType<StumpsPhysics>();
        if (stumps != null) stumps.KnockDown(incoming, hitPoint);
        CricketAudioSystem.Instance?.PlayStumpsHit(transform.position);

        // Deflect back off the stumps with a pop-up, like a real bowled ball.
        Vector3 back = -incoming;
        back.y = 0f;
        if (back.sqrMagnitude < 0.01f) back = Vector3.back;
        back.Normalize();
        rb.linearVelocity = back * incoming.magnitude * 0.35f + Vector3.up * 3f;
        rb.angularVelocity = Random.insideUnitSphere * 10f;

        var ui = CricketMatchManager.Instance;
        if (ui != null) ui.ShowMessage("OUT — BOWLED!", Color.red, 3f);

        lifeTimer = 4f;
        Debug.Log($"BallHitPhysics: bowled! incoming {incoming.magnitude:F1} m/s");
    }

    // ---------------- BAT HIT (Phase 1: real physics) ----------------

    /// <summary>
    /// Real bat-ball physics. No replacement ball, no faked direction.
    /// - Bat velocity AT the contact point (linear + angular x lever arm),
    ///   so a tip hit is harder than a handle hit and a wrist snap counts.
    /// - Reflection off the bat face (contact normal), so the shot goes
    ///   where the bat face was actually pointing, with loft from the face.
    /// - Restitution by sweet spot: full power near the sweet spot,
    ///   weaker + more sideways on an edge.
    /// - Incoming ball speed is preserved in the reflection, not discarded:
    ///   a fast ball hit with a fast bat goes further than either alone.
    /// - Still bat (&lt; block threshold): leave/miss, ball passes.
    /// - Slow bat (block threshold): defensive block, ball drops dead.
    /// The same ball keeps its Rigidbody, so it can genuinely reach the
    /// boundary on physics alone, and its lifetime is 14 s from the hit.
    /// </summary>
    void HandleBatContact(BatSwingTracker tracker, Vector3 contactPoint, Vector3 faceNormal)
    {
        if (State != BallState.Flying || rb == null || tracker == null) return;
        if (Time.time - lastBatContactTime < BatContactCooldown) return;
        lastBatContactTime = Time.time;

        float batSpeed = tracker.GetSwingSpeed();

        // Still bat: leave / miss.
        if (batSpeed < tracker.blockThreshold) return;

        // Slow swing: block, not a shot. The bat still touched the ball,
        // so this counts as contact (Hand-Eye), just not as a hit.
        if (!tracker.IsRealSwing())
        {
            touchedBat = true;
            MetaQuestVRManager.Instance?.TriggerBatHaptics(0.45f, 0.08f);
            OnBlock();
            return;
        }

        // Real swing contact: send powerful sweet-spot haptic pulse to Quest controllers
        MetaQuestVRManager.Instance?.TriggerBatHaptics(0.95f, 0.16f);

        Vector3 batVel = tracker.GetVelocityAtPoint(contactPoint);
        Vector3 incoming = rb.linearVelocity;

        // Face normal must point from bat toward ball, or the reflection
        // inverts. Unity contact normals usually do, but enforce it.
        Vector3 normal = faceNormal;
        if (normal.sqrMagnitude < 0.01f)
            normal = (transform.position - contactPoint).normalized;
        normal.Normalize();
        Vector3 toBall = transform.position - contactPoint;
        if (toBall.sqrMagnitude > 0.01f && Vector3.Dot(normal, toBall.normalized) < 0f)
            normal = -normal;

        // Reflect the ball's velocity relative to the moving bat.
        Vector3 relative = incoming - batVel;
        float vn = Vector3.Dot(relative, normal);
        Vector3 reflected = vn < 0f ? relative - 2f * vn * normal : relative;

        // Sweet spot: 0.75 restitution in the middle, 0.35 on a bad edge.
        float sweetDist = Vector3.Distance(contactPoint, tracker.GetSweetSpotPosition());
        float restitution = Mathf.Lerp(0.75f, 0.35f, Mathf.Clamp01(sweetDist / 0.35f));

        Vector3 exit = reflected * restitution + batVel * 0.85f;
        float exitSpeed = Mathf.Clamp(exit.magnitude, MinExitSpeed, MaxExitSpeed);
        if (exit.sqrMagnitude < 0.01f) exit = normal * exitSpeed;
        else exit = exit.normalized * exitSpeed;

        rb.linearVelocity = exit;
        // Spin from the bat's rotation + a little loft spin, like a real shot.
        rb.angularVelocity = tracker.GetAngularVelocity() * 0.5f
            + Vector3.Cross(exit.normalized, Vector3.up) * exitSpeed * 0.2f;

        touchedBat = true;
        if (sweetDist < 0.18f) CricketAudioSystem.Instance?.PlayBatCrack(contactPoint);
        else CricketAudioSystem.Instance?.PlayEdgeSnick(contactPoint);

        State = BallState.Hit;
        bounces = 0;
        boundaryResolved = false;
        lifeTimer = 14f;

        var ui = CricketMatchManager.Instance;
        if (ui != null) ui.ShowSpeed(exitSpeed);
        Debug.Log($"BallHitPhysics: REAL HIT! bat {batSpeed:F1} m/s at contact, sweetDist {sweetDist:F2} m, restitution {restitution:F2} -> ball {exitSpeed:F1} m/s ({exitSpeed * 3.6f:F0} km/h) dir {exit.normalized}");
    }

    // Legacy trigger path, kept only so old callers still compile.
    // Phase 1 uses HandleBatContact above.
    void OnBatHit(BatSwingTracker tracker)
    {
        float batSpeed = tracker.GetSwingSpeed(); // m/s, real swing
        Vector3 swingDir = tracker.GetSwingDirection();

        float exitSpeed = Mathf.Clamp(batSpeed * HitTransfer, MinExitSpeed, MaxExitSpeed);
        Vector3 dir = swingDir * 0.9f + Vector3.up * 0.45f;
        if (dir.sqrMagnitude < 0.01f) dir = Vector3.up;
        dir.Normalize();

        Debug.Log($"BallHitPhysics: HIT! bat {batSpeed:F1} m/s -> ball {exitSpeed:F1} m/s ({exitSpeed * 3.6f:F0} km/h)");
        // Prevent this scripted delivery from being counted as a dot when it
        // is replaced by the free-flight struck ball below.
        State = BallState.Dead;
        SpawnHitBall(transform.position, dir * exitSpeed);
        Destroy(gameObject); // scripted ball replaced by a pure-physics ball
    }

    void OnBlock()
    {
        // Defensive block: usually the ball drops dead near the bat.
        // Sometimes it's an edge and flies to the keeper (CAUGHT BEHIND!).
        if (Random.value < 0.4f)
        {
            var keeper = FindAnyObjectByType<WicketKeeper>();
            Vector3 dir;
            if (keeper != null)
            {
                dir = keeper.transform.position - transform.position;
            }
            else
            {
                dir = -rb.linearVelocity;
            }
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) dir = Vector3.back;
            dir.Normalize();
            rb.linearVelocity = dir * 7f + Vector3.up * 2.5f;
            rb.angularVelocity = Random.insideUnitSphere * 8f;

            // Law 33 (Caught): the ball touched the bat, so a catch taken
            // before it touches the ground is OUT -- even though this was
            // only a defensive block, not a full swing. Mark it a live hit
            // ball (same as a real swing) so WouldBeCaughtOut and
            // MarkCaught() adjudicate a keeper/slip catch as CAUGHT BEHIND
            // instead of a dot ball. Before this fix the ball stayed in
            // State == Flying with touchedBat unset, so the keeper gathering
            // it was always scored a dot.
            touchedBat = true;
            State = BallState.Hit;
            bounces = 0;
            boundaryResolved = false;
            lifeTimer = 14f;
            CricketAudioSystem.Instance?.PlayEdgeSnick(transform.position);
            Debug.Log("BallHitPhysics: EDGED! flying to the keeper (live hit ball, catch = OUT)...");
        }
        else
        {
            rb.linearVelocity = rb.linearVelocity * 0.12f + Vector3.up * 1.2f;
            rb.angularVelocity *= 0.2f;
            Debug.Log("BallHitPhysics: blocked.");
        }
    }

    // A fresh ball with no scripted flight — pure rigid-body physics from here.
    void SpawnHitBall(Vector3 pos, Vector3 velocity)
    {
        var mf = GetComponent<MeshFilter>();
        var mr = GetComponent<MeshRenderer>();
        var sc = GetComponent<SphereCollider>();
        Vector3 ballScale = transform.lossyScale;

        var go = new GameObject("HitBall");
        go.transform.position = pos;
        // Match the source prefab's world scale. Without this, its scaled
        // mesh/collider become full prefab-size again after a bat strike.
        go.transform.localScale = ballScale;
        BallThrower.TrackMatchBall(go);

        if (mf != null)
        {
            var n = go.AddComponent<MeshFilter>();
            n.sharedMesh = mf.sharedMesh;
        }
        if (mr != null)
        {
            var n = go.AddComponent<MeshRenderer>();
            n.sharedMaterials = mr.sharedMaterials;
        }
        var col = go.AddComponent<SphereCollider>();
        col.radius = sc != null ? sc.radius : 0.036f;
        if (sc != null) col.material = sc.material;

        var nrb = go.AddComponent<Rigidbody>();
        nrb.mass = BallMass;
        nrb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

        var hp = go.AddComponent<BallHitPhysics>();
        hp.DeliveringBowler = DeliveringBowler;
        hp.BeginHit(velocity);

        var ui = CricketMatchManager.Instance;
        if (ui != null) ui.ShowSpeed(velocity.magnitude);
    }

    public void BeginHit(Vector3 velocity)
    {
        rb = GetComponent<Rigidbody>();
        State = BallState.Hit;
        rb.linearVelocity = velocity;
        // A touch of backspin, like a real lofted shot.
        rb.angularVelocity = Vector3.Cross(velocity.normalized, Vector3.up) * velocity.magnitude * 0.4f;
        lifeTimer = 14f;
    }

    // ---------------- Boundary + cleanup ----------------

    void Update()
    {
        if (State == BallState.Flying && !adjudicatedWide)
            CheckForWide();

        if (State == BallState.Hit && !boundaryResolved)
        {
            var m = CricketMatchManager.Instance;
            if (m != null)
            {
                Vector3 d = transform.position - m.PitchCentre;
                d.y = 0f;
                if (d.magnitude > m.boundaryRadius)
                {
                    boundaryResolved = true;
                    bool six = bounces == 0;
                    State = BallState.Dead;
                    Resolve(six ? CricketMatchManager.DeliveryResult.BoundarySix : CricketMatchManager.DeliveryResult.BoundaryFour);
                    m.ShowMessage(six ? "SIX!" : "FOUR!", Color.yellow, 3f);
                    CricketAudioSystem.Instance?.PlayCrowdCheer(six ? 1.0f : 0.8f);
                    Debug.Log($"BallHitPhysics: {(six ? "SIX" : "FOUR")} (bounces={bounces})");

                    // A boundary ends the ball's playable life. Remove it now
                    // instead of leaving a stray ball visible for the 14s
                    // free-flight timeout or making the next delivery wait.
                    if (rb != null)
                    {
                        rb.linearVelocity = Vector3.zero;
                        rb.angularVelocity = Vector3.zero;
                        rb.isKinematic = true;
                    }
                    Destroy(gameObject);
                    return;
                }
            }
        }

        if (State != BallState.Flying)
        {
            lifeTimer -= Time.deltaTime;
            if (lifeTimer <= 0f)
            {
                BallThrower.ReleaseMatchBall(gameObject);
                Destroy(gameObject);
            }
            return;
        }

        // Delivery lifecycle for unhit balls:
        // A live delivery that was left or missed by the batter
        // settles cleanly as a Dot ball so the bowler can bowl the next ball.
        staleTimer += Time.deltaTime;
        bool stoppedMoving = rb != null && rb.linearVelocity.magnitude < 0.35f && staleTimer > 1.2f;
        var matchInstance = CricketMatchManager.Instance;
        bool passedWickets = matchInstance != null && matchInstance.Stumps != null && 
            (transform.position.z > matchInstance.Stumps.transform.position.z + 1.2f || staleTimer > 3.5f);

        if (stoppedMoving || passedWickets || transform.position.y < -2f)
        {
            State = BallState.Dead;
            lifeTimer = 0.6f;
            Resolve(CricketMatchManager.DeliveryResult.Dot);
            BallThrower.ReleaseMatchBall(gameObject);
        }
    }

    /// <summary>
    /// Law 22 (Wide), judged against the BATSMAN, not a fixed distance
    /// from the stumps: the wide lines move with the striker's guard
    /// position. A ball passing outside the striker's reach at the
    /// popping crease is a Wide (1 run + extra ball); a ball on a normal
    /// line and length is never wide just because the stumps are elsewhere.
    /// Adjudicated once, when the ball passes the wicket line.
    /// </summary>
    void CheckForWide()
    {
        var match = CricketMatchManager.Instance;
        var flight = GetComponent<BallFlightData>();
        if (match == null || match.Stumps == null || flight == null) return;

        Vector3 direction = flight.deliveryDirection;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.001f) return;
        direction.Normalize();

        Vector3 fromWicket = transform.position - match.Stumps.transform.position;
        fromWicket.y = 0f;
        if (Vector3.Dot(fromWicket, direction) < 0f) return;

        adjudicatedWide = true;

        // Lateral axis across the pitch, from the delivery direction.
        Vector3 lateralDir = Vector3.Cross(Vector3.up, direction).normalized;
        // The striker's guard position is the wide-line reference (Law 22):
        // the VR player (XR Origin) when present, else the scene striker,
        // else 0.6 m in front of the stumps toward the bowler.
        Vector3 strikerPos = GetStrikerGuardPosition();

        bool isWide;
        if (MCCLawsManager.Instance != null)
        {
            // MCCLawsManager measures the offset from the reference point
            // passed in: passing the batsman makes the call batsman-relative.
            // A ball that touched bat or pad is never wide (Law 22.4.2).
            isWide = MCCLawsManager.Instance.CheckWideBall(
                transform.position, strikerPos, lateralDir, true, touchedBat);
        }
        else
        {
            // Same margins as MCC Law 22 (0.89 m off side, 0.35 m leg side),
            // measured from the batsman when the laws manager is absent.
            float lateral = Vector3.Dot(transform.position - strikerPos, lateralDir);
            isWide = !touchedBat && (lateral > 0.89f || lateral < -0.35f);
            if (isWide && match != null)
                match.ShowMessage("WIDE BALL", Color.yellow);
        }

        if (!isWide)
        {
            Debug.Log("BallHitPhysics: ball inside the batsman's wide lines, not a wide.");
            return;
        }

        State = BallState.Dead;
        if (rb != null)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.isKinematic = true;
        }
        lifeTimer = 1.5f;
        Resolve(CricketMatchManager.DeliveryResult.Wide);
        Debug.Log($"BallHitPhysics: wide ball called against the batsman at {strikerPos} (Law 22).");
    }

    /// <summary>
    /// Where the striker is standing his guard, in world space. The VR
    /// player IS the striker, so the XR Origin is the first choice; the
    /// scene striker model is the fallback on PC without a headset.
    /// </summary>
    Vector3 GetStrikerGuardPosition()
    {
        var match = CricketMatchManager.Instance;

        // 1) VR player (XR Origin sits at the batting crease).
        var xrGo = GameObject.Find("XR Origin (VR)");
        if (xrGo != null)
        {
            Vector3 p = xrGo.transform.position;
            p.y = 0f;
            return p;
        }

        // 2) Scene striker model (not the non-striker clone).
        foreach (var pm in FindObjectsByType<PlayerMovement>(FindObjectsInactive.Include))
        {
            if (pm != null && !pm.gameObject.name.Contains("NonStriker"))
            {
                Vector3 p = pm.transform.position;
                p.y = 0f;
                return p;
            }
        }

        // 3) Fallback: 0.6 m in front of the striker's stumps, toward the bowler.
        if (match != null && match.Stumps != null)
        {
            Vector3 stumpsPos = match.Stumps.transform.position;
            var bowler = FindAnyObjectByType<BowlingManager>();
            Vector3 towardBowler = bowler != null
                ? (bowler.transform.position - stumpsPos)
                : Vector3.back;
            towardBowler.y = 0f;
            if (towardBowler.sqrMagnitude < 0.01f) towardBowler = Vector3.back;
            Vector3 p = stumpsPos + towardBowler.normalized * 0.6f;
            p.y = 0f;
            return p;
        }

        return transform.position;
    }

    void Resolve(CricketMatchManager.DeliveryResult result)
    {
        if (outcomeRecorded) return;
        outcomeRecorded = true;
        if (CricketMatchManager.Instance != null)
            CricketMatchManager.Instance.ResolveDelivery(this, result);
    }

}
