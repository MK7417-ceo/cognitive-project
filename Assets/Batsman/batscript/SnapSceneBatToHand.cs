using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// Corrects the cricket bat's size, placement, and orientation.
/// Automatically snaps the bat directly into the batsman's hands (BatHolder),
/// strips out any giant scale distortions or skyward offsets, scales the bat
/// to authentic real-world dimensions (0.965 m, MCC Law 5), and points the blade downwards
/// in the proper batting stance.
///
/// Item 5: the VR player IS the batsman. When a real VR right controller is
/// tracked, the bat parents to it instead of the scene batsman's BatHolder.
/// On PC (no headset) it stays on BatHolder and the mouse swing keeps working.
/// </summary>
[ExecuteAlways]
public class SnapSceneBatToHand : MonoBehaviour
{
    [Header("Bat & Hand Targets")]
    [Tooltip("Scene instance of the cricket bat")]
    public GameObject batInstance;

    [Tooltip("BatHolder transform located on the batsman's hand")]
    public Transform batHolder;

    [Header("Placement & Stance Offsets")]
    public Vector3 localPosOffset = Vector3.zero;
    public Vector3 localRotOffset = new Vector3(0f, 0f, 0f);

    [Header("Realistic Dimensions")]
    [Tooltip("Standard adult cricket bat length in meters (MCC Law 5: maximum 0.965 m / 38 inches)")]
    public float realBatLength = 0.965f;

    [Header("VR Hand Tracking (Item 5)")]
    [Tooltip("When a real VR right controller is tracked, the bat parents to it instead of the scene batsman's BatHolder — the VR player IS the batsman. PC fallback (no headset) keeps BatHolder + mouse swing.")]
    public bool attachToVRRightHand = true;

    [Header("Real Bat Physics (Phase 1)")]
    [Tooltip("Give the bat a solid (non-trigger) collider from its mesh bounds, so the ball bounces off the blade with real physics instead of passing through or relying on a trigger.")]
    public bool ensureBatCollider = true;

    [Tooltip("If true, add BatVRGrab so the bat can be grabbed with a VR controller. In the editor, the scene still needs XR controller interactors (XR Origin Action-based controllers) for grabbing to work; without them the bat falls back to mouse/keyboard movement and this only logs a warning.")]
    public bool enableVRGrab = true;

    void Awake()
    {
        FixBatAndAttachToHand();
    }

    void OnEnable()
    {
        FixBatAndAttachToHand();
    }

    void Start()
    {
        FixBatAndAttachToHand();
    }

    void Update()
    {
        // If bat is currently held in VR by Meta Quest controller, do NOT yank it away!
        if (batInstance != null)
        {
            var grab = batInstance.GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();
            if (grab != null && grab.isSelected)
            {
                return;
            }
        }

        if (batInstance == null || batHolder == null || batInstance.transform.parent != GetPreferredBatHolder())
        {
            FixBatAndAttachToHand();
        }
    }

    /// <summary>
    /// True only when a real headset/controller is actually tracked — not
    /// merely when the runtime controller objects exist (the VR manager
    /// builds those even with no headset connected).
    /// </summary>
    public static bool IsVRHandTracked()
    {
        if (XRSettings.isDeviceActive) return true;
        var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        return right.isValid;
    }

    /// <summary>
    /// Where the bat belongs right now. When a real VR right controller is
    /// tracked, the bat parents to it — the VR player IS the batsman.
    /// Otherwise (PC, no headset) it stays on the scene batsman's BatHolder.
    /// </summary>
    public Transform GetPreferredBatHolder()
    {
        if (attachToVRRightHand && IsVRHandTracked())
        {
            var vr = MetaQuestVRManager.Instance;
            if (vr != null && vr.rightControllerObj != null)
                return vr.rightControllerObj.transform;

            var rightHand = GameObject.Find("RightHand Controller");
            if (rightHand != null) return rightHand.transform;
        }
        return batHolder;
    }

    /// <summary>
    /// Snaps the bat directly into the batsman's hands and scales it correctly.
    /// </summary>
    public void FixBatAndAttachToHand()
    {
        ResolveReferences();

        if (batInstance == null || batHolder == null)
        {
            Debug.LogError("SnapSceneBatToHand: Could not find batInstance or batHolder in scene.");
            return;
        }

        // Item 5: VR right hand when a headset is tracked, else BatHolder.
        Transform holder = GetPreferredBatHolder();
        if (holder == null) holder = batHolder;

        // 1. Reset ALL child transform distortions (removes 400x scale & skyward position offsets).
        // The XRI handle attach (VR_BatHandleAttach) keeps its grip offset.
        foreach (Transform child in batInstance.GetComponentsInChildren<Transform>(true))
        {
            if (child != batInstance.transform && child.name != "VR_BatHandleAttach")
            {
                child.localPosition = Vector3.zero;
                child.localRotation = Quaternion.identity;
                child.localScale = Vector3.one;
            }
        }

        // 2. Parent the bat directly under the holder's hand (BatHolder on PC,
        // tracked right controller in VR)
        batInstance.transform.SetParent(holder, false);
        batInstance.transform.localPosition = Vector3.zero;
        batInstance.transform.localRotation = Quaternion.identity;

        // 3. Compute realistic real-world uniform scale based on mesh bounds
        var mf = batInstance.GetComponentInChildren<MeshFilter>();
        if (mf != null && mf.sharedMesh != null)
        {
            Vector3 meshBounds = mf.sharedMesh.bounds.size;
            float maxDim = Mathf.Max(meshBounds.x, Mathf.Max(meshBounds.y, meshBounds.z));

            if (maxDim > 0.001f)
            {
                // Account for the holder's lossy scale (BatHolder sits under
                // the scaled batsman model on PC; the VR controller is scale 1)
                float parentScale = Mathf.Abs(holder.lossyScale.y);
                if (parentScale < 0.0001f) parentScale = 1f;

                float targetUniformScale = realBatLength / (maxDim * parentScale);
                batInstance.transform.localScale = Vector3.one * targetUniformScale;

                // Determine longest mesh axis (the bat blade)
                Vector3 longestAxis = Vector3.up;
                if (meshBounds.x > meshBounds.y && meshBounds.x > meshBounds.z)
                    longestAxis = Vector3.right;
                else if (meshBounds.z > meshBounds.y && meshBounds.z > meshBounds.x)
                    longestAxis = Vector3.forward;

                // Batting stance pose: blade points downward toward the crease
                Quaternion alignDown = Quaternion.FromToRotation(longestAxis, Vector3.down);
                batInstance.transform.localRotation = alignDown * Quaternion.Euler(localRotOffset);

                // Offset handle into the batsman's palm
                batInstance.transform.localPosition = new Vector3(0f, -0.1f, 0f) + localPosOffset;

                Debug.Log($"SnapSceneBatToHand: Bat scaled to {realBatLength}m (scale x{targetUniformScale:F4}) and placed in batsman's hand.");
            }
        }

        // 4. Ensure Rigidbody is kinematic so physics doesn't drop the bat
        var rb = batInstance.GetComponent<Rigidbody>();
        if (rb != null)
        {
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.detectCollisions = true;
        }

        // 5. Ensure bat has BatSwingTracker attached for hit detection
        if (batInstance.GetComponent<BatSwingTracker>() == null)
        {
            batInstance.AddComponent<BatSwingTracker>();
        }

        // 6. Phase 1: solid blade collider + kinematic rigidbody + VR grab.
        // Without this the ball has nothing solid to collide with: it either
        // passes through the bat or only fires a trigger with a faked shot.
        if (ensureBatCollider)
        {
            EnsureSolidBatCollider();
        }

        if (enableVRGrab && batInstance.GetComponent<BatVRGrab>() == null)
        {
            batInstance.AddComponent<BatVRGrab>();
            Debug.Log("SnapSceneBatToHand: BatVRGrab added. Grabbing also needs XR controller interactors in the scene (see BatVRGrab notes); without them the bat keeps working with mouse/keyboard.");
        }
    }

    void EnsureSolidBatCollider()
    {
        // Rigidbody on the root: child colliders then form one compound body.
        var rb = batInstance.GetComponent<Rigidbody>();
        if (rb == null)
        {
            rb = batInstance.AddComponent<Rigidbody>();
        }
        rb.isKinematic = true;
        rb.useGravity = false;
        rb.detectCollisions = true;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        // Item 6: a real cricket bat weighs 1.1-1.4 kg (~1.18 kg). The body
        // is kinematic (the hand moves it), so the mass changes no behaviour
        // today — it is the correct value if the bat ever goes dynamic.
        rb.mass = RealWorldPhysics.RealBatMassKg;

        // Solid collider on the mesh child, sized from the mesh itself, so it
        // always matches the visible blade whatever the FBX import scale was.
        var mf = batInstance.GetComponentInChildren<MeshFilter>();
        if (mf != null && mf.sharedMesh != null)
        {
            var go = mf.gameObject;
            var box = go.GetComponent<BoxCollider>();
            if (box == null)
            {
                // Remove a trigger mesh collider first, if the FBX brought one:
                // a trigger can never produce a real physics bounce.
                var existing = go.GetComponent<Collider>();
                if (existing != null) Destroy(existing);
                box = go.AddComponent<BoxCollider>();
            }
            box.size = mf.sharedMesh.bounds.size;
            box.center = mf.sharedMesh.bounds.center;
            box.isTrigger = false;
        }

        // Any other trigger collider under the bat would swallow the solid
        // contact, so force them solid too. This is intentional for Phase 1:
        // the bat is a physical object, not a trigger zone.
        foreach (var col in batInstance.GetComponentsInChildren<Collider>(true))
        {
            col.isTrigger = false;
        }
    }

    void ResolveReferences()
    {
        // 1. Locate BatHolder under batsman if missing
        if (batHolder == null)
        {
            var bh = GameObject.Find("BatHolder");
            if (bh != null)
            {
                batHolder = bh.transform;
            }
            else
            {
                // Search under batsman hierarchy
                var batsman = FindAnyObjectByType<PlayerMovement>(FindObjectsInactive.Include);
                if (batsman != null)
                {
                    var allTransforms = batsman.GetComponentsInChildren<Transform>(true);
                    foreach (var t in allTransforms)
                    {
                        string n = t.name.ToLower();
                        if (n.Contains("righthand") || n.Contains("right_hand") || n.Contains("r_hand") || n.Contains("wrist"))
                        {
                            var holderObj = new GameObject("BatHolder");
                            holderObj.transform.SetParent(t, false);
                            holderObj.transform.localPosition = Vector3.zero;
                            holderObj.transform.localRotation = Quaternion.identity;
                            batHolder = holderObj.transform;
                            break;
                        }
                    }
                    if (batHolder == null) batHolder = batsman.transform;
                }
            }
        }

        // 2. Locate Bat instance if missing
        if (batInstance == null)
        {
            var batObj = GameObject.Find("Cricket bat 2_0");
            if (batObj != null)
            {
                batInstance = batObj;
            }
            else
            {
                batInstance = FindBatMeshObject();
            }
        }
    }

    static GameObject FindBatMeshObject()
    {
        foreach (var mf in FindObjectsByType<MeshFilter>(FindObjectsInactive.Include))
        {
            var go = mf.gameObject;
            if (mf.sharedMesh == null) continue;
            string n = go.name.ToLower();
            if (!n.Contains("bat") || n.Contains("holder") || n.Contains("manager")) continue;

            while (go.transform.parent != null &&
                   go.transform.parent.name.ToLower().Contains("bat") &&
                   !go.transform.parent.name.Contains("Holder") &&
                   !go.transform.parent.name.Contains("manager"))
            {
                go = go.transform.parent.gameObject;
            }
            return go;
        }
        return null;
    }
}
