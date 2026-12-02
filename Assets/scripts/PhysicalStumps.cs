using System.Collections;
using UnityEngine;

/// <summary>
/// Physical 3D Cricket Wicket conforming strictly to MCC Law 8 & Law 29.
/// - 3 Wooden Stumps (Off, Middle, Leg) exactly 28 inches (71.12cm) high across 9 inches (22.86cm) width.
/// - 2 Wooden Bails resting across top grooves.
/// - When ball strikes, bails fly off with realistic rigid-body physics & wood clatter audio.
/// - Detects Hit Wicket (Law 35) when striker's bat or person dislodges a bail during stroke.
/// </summary>
public class PhysicalStumps : MonoBehaviour
{
    public static PhysicalStumps StrikerWickets { get; private set; }
    public static PhysicalStumps NonStrikerWickets { get; private set; }

    [Header("Wicket Geometry (MCC Law 8)")]
    public float stumpHeight = 0.7112f; // 28 inches
    public float stumpDiameter = 0.038f; // ~1.5 inches
    public float overallWidth = 0.2286f; // 9 inches
    public float bailLength = 0.1095f;  // 4.31 inches

    GameObject[] stumps = new GameObject[3];
    GameObject[] bails = new GameObject[2];

    Vector3[] originalStumpPos = new Vector3[3];
    Quaternion[] originalStumpRot = new Quaternion[3];
    Vector3[] originalBailPos = new Vector3[2];
    Quaternion[] originalBailRot = new Quaternion[2];

    bool isBroken = false;
    public bool IsBroken => isBroken;

    public static PhysicalStumps Build(Vector3 position, Vector3 pitchFacingDir, bool isStrikerEnd = true)
    {
        // 1. Clean up existing physical wickets if re-spawning
        string targetName = isStrikerEnd ? "PhysicalStumps_Striker" : "PhysicalStumps_NonStriker";
        var existing = GameObject.Find(targetName);
        if (existing != null) Destroy(existing);

        // 2. Prevent duplicate wickets: Hide the stadium's built-in static non-physical wicket
        if (isStrikerEnd)
        {
            var staticStumps = GameObject.Find("stumps batsman side");
            if (staticStumps != null)
            {
                // Align physical stumps with the exact stadium crease location
                position = staticStumps.transform.position;
                foreach (var r in staticStumps.GetComponentsInChildren<Renderer>(true))
                    r.enabled = false;
            }

            var staticBails = GameObject.Find("bails");
            if (staticBails != null)
            {
                foreach (var r in staticBails.GetComponentsInChildren<Renderer>(true))
                    r.enabled = false;
            }
        }

        var go = new GameObject(targetName);
        go.transform.position = position;
        go.transform.rotation = Quaternion.LookRotation(pitchFacingDir, Vector3.up);

        var ps = go.AddComponent<PhysicalStumps>();
        ps.ConstructWicket();

        if (isStrikerEnd) StrikerWickets = ps;
        else NonStrikerWickets = ps;

        return ps;
    }

    void ConstructWicket()
    {
        // Lateral direction perpendicular to pitch facing
        Vector3 lateral = transform.right;
        float spacing = overallWidth / 2f; // distance between stump centers = 4.5 inches (0.1143m)

        Material woodMat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
        woodMat.color = new Color(0.85f, 0.72f, 0.48f); // natural willow wood tone

        // 1. Build 3 Stumps (Off, Middle, Leg)
        for (int i = 0; i < 3; i++)
        {
            float xOffset = (i - 1) * spacing;
            var stump = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            stump.name = i == 0 ? "OffStump" : (i == 1 ? "MiddleStump" : "LegStump");
            stump.transform.SetParent(transform, false);
            stump.transform.localPosition = new Vector3(xOffset, stumpHeight * 0.5f, 0f);
            stump.transform.localScale = new Vector3(stumpDiameter, stumpHeight * 0.5f, stumpDiameter);

            stump.GetComponent<Renderer>().sharedMaterial = woodMat;
            var col = stump.GetComponent<CapsuleCollider>();
            if (col != null) col.isTrigger = false;

            var rb = stump.AddComponent<Rigidbody>();
            // Item 6: a real stump weighs ~0.30 kg (0.7112 m of willow,
            // 0.035-0.038 m diameter, willow density ~450 kg/m3). 1.2 kg was
            // ~4x too heavy, so a hit ball barely moved the stumps.
            rb.mass = RealWorldPhysics.RealStumpMassKg;
            rb.isKinematic = true; // Firmly in ground until dislodged
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            // Add hit listener
            var detector = stump.AddComponent<StumpHitDetector>();
            detector.parentWicket = this;

            stumps[i] = stump;
            originalStumpPos[i] = stump.transform.localPosition;
            originalStumpRot[i] = stump.transform.localRotation;
        }

        // 2. Build 2 Bails (resting on grooves)
        float bailHeight = stumpHeight + 0.015f;
        for (int b = 0; b < 2; b++)
        {
            float xOffset = (b == 0) ? -spacing * 0.5f : spacing * 0.5f;
            var bail = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            bail.name = b == 0 ? "Bail_OffMiddle" : "Bail_MiddleLeg";
            bail.transform.SetParent(transform, false);
            bail.transform.localPosition = new Vector3(xOffset, bailHeight, 0f);
            bail.transform.localRotation = Quaternion.Euler(0f, 0f, 90f); // Horizontal across stumps
            bail.transform.localScale = new Vector3(0.018f, bailLength * 0.5f, 0.018f);

            bail.GetComponent<Renderer>().sharedMaterial = woodMat;
            var rb = bail.AddComponent<Rigidbody>();
            rb.mass = RealWorldPhysics.RealBailMassKg; // real bail ~0.03-0.05 kg
            rb.isKinematic = true;

            bails[b] = bail;
            originalBailPos[b] = bail.transform.localPosition;
            originalBailRot[b] = bail.transform.localRotation;
        }
    }

    /// <summary>
    /// Law 29: Breaks the wicket fairly when struck by ball or bat.
    /// </summary>
    public void BreakWicket(Vector3 hitPoint, Vector3 hitVelocity, bool byBat = false)
    {
        if (isBroken) return;
        isBroken = true;

        // Dislodge bails into the air with impulse
        for (int b = 0; b < bails.Length; b++)
        {
            if (bails[b] != null)
            {
                var rb = bails[b].GetComponent<Rigidbody>();
                if (rb != null)
                {
                    rb.isKinematic = false;
                    Vector3 bailImpulse = hitVelocity.normalized * Random.Range(3.5f, 6.5f) + Vector3.up * Random.Range(3.0f, 5.5f);
                    rb.linearVelocity = bailImpulse;
                    rb.angularVelocity = Random.insideUnitSphere * 20f;
                }
            }
        }

        // Knock nearest stump loose
        int nearestIdx = 1; // default middle stump
        float minDist = float.MaxValue;
        for (int i = 0; i < stumps.Length; i++)
        {
            float d = Vector3.Distance(stumps[i].transform.position, hitPoint);
            if (d < minDist) { minDist = d; nearestIdx = i; }
        }

        if (stumps[nearestIdx] != null)
        {
            var rb = stumps[nearestIdx].GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.isKinematic = false;
                rb.linearVelocity = hitVelocity.normalized * Random.Range(2.0f, 4.0f) + Vector3.up * 1.5f;
                rb.angularVelocity = Random.insideUnitSphere * 8f;
            }
        }

        // Audio effect
        if (CricketAudioSystem.Instance != null)
        {
            CricketAudioSystem.Instance.PlayStumpsHit(transform.position);
        }

        if (byBat && MCCLawsManager.Instance != null)
        {
            MCCLawsManager.Instance.RecordHitWicket();
        }

        StartCoroutine(ResetWicketAfterDelay(4.5f));
    }

    IEnumerator ResetWicketAfterDelay(float delay)
    {
        yield return new WaitForSeconds(delay);
        ResetWicket();
    }

    public void ResetWicket()
    {
        isBroken = false;
        for (int i = 0; i < stumps.Length; i++)
        {
            if (stumps[i] != null)
            {
                var rb = stumps[i].GetComponent<Rigidbody>();
                if (rb != null)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                    rb.isKinematic = true;
                }
                stumps[i].transform.localPosition = originalStumpPos[i];
                stumps[i].transform.localRotation = originalStumpRot[i];
            }
        }

        for (int b = 0; b < bails.Length; b++)
        {
            if (bails[b] != null)
            {
                var rb = bails[b].GetComponent<Rigidbody>();
                if (rb != null)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                    rb.isKinematic = true;
                }
                bails[b].transform.localPosition = originalBailPos[b];
                bails[b].transform.localRotation = originalBailRot[b];
            }
        }
    }
}

/// <summary>
/// Detects physical collision from ball or bat directly on a stump.
/// </summary>
public class StumpHitDetector : MonoBehaviour
{
    public PhysicalStumps parentWicket;

    void OnCollisionEnter(Collision collision)
    {
        if (parentWicket == null || parentWicket.IsBroken) return;

        // 1. Struck by cricket ball
        if (collision.gameObject.name.ToLower().Contains("ball") || collision.gameObject.GetComponent<BallHitPhysics>() != null)
        {
            var ballPhysics = collision.gameObject.GetComponent<BallHitPhysics>();
            if (ballPhysics != null)
            {
                // Only a live delivery (or a ball the batsman hit back onto
                // his own stumps — "played on", Law 32.1.1) breaks the
                // wicket. A dead ball rolling into the stumps does not.
                if (ballPhysics.State == BallHitPhysics.BallState.Dead) return;
                // Law 32.1.2: ball that touched another player/umpire first
                // is not a bowled dismissal — leave the stumps standing.
                if (ballPhysics.TouchedOtherPlayer) return;
                // Resolve the dismissal through the ball (trigger zone is the
                // primary path; this solid hit is the second path, and the
                // call is a no-op if the trigger already resolved it).
                // KnockDown below breaks the wicket visually either way.
                ballPhysics.TryBowledFromStumpHit(collision.GetContact(0).point, collision.relativeVelocity);
            }
            Vector3 vel = collision.relativeVelocity;
            parentWicket.BreakWicket(collision.GetContact(0).point, vel, false);
            return;
        }

        // 2. Struck by striker's bat (Law 35 Hit Wicket)
        var bat = collision.gameObject.GetComponentInParent<BatSwingTracker>();
        if (bat != null)
        {
            Vector3 vel = bat.GetVelocityAtPoint(collision.GetContact(0).point);
            parentWicket.BreakWicket(collision.GetContact(0).point, vel, true);
        }
    }
}

