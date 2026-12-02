using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.UI;
using UnityEngine.XR.Management;
using Unity.XR.CoreUtils;

/// <summary>
/// Comprehensive Meta Quest 3 & Quest 3S Virtual Reality Manager.
/// Provides full end-to-end connection for Meta Quest headsets:
///   1. Automatic 6DoF Headset & Touch Plus Controller Tracking (OpenXR / Oculus Link & Standalone).
///   2. Dual-hand Direct & Ray Interactors for physically gripping the bat and interacting with menus.
///   3. Realistic Bat Handle Grip with two-handed support and sweet-spot Haptic feedback.
///   4. Real-world roomscale stance calibration & pitch crease alignment.
///   5. High refresh-rate tuning (90Hz / 120Hz) optimized for Quest 3 / 3S Snapdragon XR2 Gen 2.
/// </summary>
public class MetaQuestVRManager : MonoBehaviour
{
    public static MetaQuestVRManager Instance { get; private set; }

    [Header("VR Rig References")]
    public XROrigin xrOrigin;
    public Transform cameraOffset;
    public Camera vrCamera;
    public GameObject leftControllerObj;
    public GameObject rightControllerObj;

    [Header("Bat Interaction")]
    public GameObject cricketBat;
    public XRGrabInteractable batGrabInteractable;
    public Transform batHandleAttach;

    [Header("Quest 3 / 3S Performance")]
    public float targetRefreshRate = 90f;
    public bool enableDynamicFoveation = true;

    private XRDirectInteractor leftDirectInteractor;
    private XRDirectInteractor rightDirectInteractor;
    private XRInteractionManager interactionManager;

    /// <summary>
    /// True once an XR display subsystem is actually running (immersive VR,
    /// not a flat desktop mirror). Other systems (CameraSwitcher) read this
    /// to stay on the VR camera while the headset is active.
    /// </summary>
    public static bool IsImmersiveVRActive { get; private set; }

    private string lastReadinessVerdict;
    private float readinessCheckTimer;
    private bool xrUIInputInstalled;
    private bool wasImmersiveVRActive;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoInitializeVR()
    {
        if (FindFirstObjectByType<MetaQuestVRManager>() != null) return;

        var vrManagerGo = new GameObject("MetaQuest_VRManager");
        vrManagerGo.AddComponent<MetaQuestVRManager>();
        DontDestroyOnLoad(vrManagerGo);
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    private void Start()
    {
        SetupInteractionManager();
        SetupXROrigin();
        SetupControllers();
        SetupCricketBatInteraction();
        ApplyQuest3Optimizations();
        // NOTE: do NOT align to the crease here. The lobby owns the rig
        // position until the match starts: the player starts INSIDE the
        // pavilion, and aligning here used to teleport them to the pitch
        // while the Auth/Lobby panel sat 62 m away, unreachable.
        // VRLobbyManager.StartBowling calls AlignPlayerToCrease() instead.
        LogVRReadiness();
    }

    private void Update()
    {
        HandleRecenterInput();

        // XR subsystems can finish initializing after the first frame, so
        // re-check once a second and log only when the verdict changes.
        readinessCheckTimer += Time.unscaledDeltaTime;
        if (readinessCheckTimer >= 1f)
        {
            readinessCheckTimer = 0f;
            LogVRReadiness();
        }
    }

    #region XR Origin & Controller Hierarchy Setup

    private void SetupInteractionManager()
    {
        interactionManager = FindFirstObjectByType<XRInteractionManager>();
        if (interactionManager == null)
        {
            var mgrGo = new GameObject("XR Interaction Manager");
            interactionManager = mgrGo.AddComponent<XRInteractionManager>();
        }
    }

    private void SetupXROrigin()
    {
        xrOrigin = FindFirstObjectByType<XROrigin>();
        if (xrOrigin == null)
        {
            var originGo = GameObject.Find("XR Origin (VR)");
            if (originGo != null) xrOrigin = originGo.GetComponent<XROrigin>();
        }

        if (xrOrigin != null)
        {
            vrCamera = xrOrigin.Camera;
            cameraOffset = xrOrigin.CameraFloorOffsetObject != null ? xrOrigin.CameraFloorOffsetObject.transform : xrOrigin.transform;
        }
        else
        {
            // Build fresh XR Origin if absent
            var originGo = new GameObject("XR Origin (VR)");
            xrOrigin = originGo.AddComponent<XROrigin>();
            
            var offsetGo = new GameObject("Camera Offset");
            offsetGo.transform.SetParent(originGo.transform, false);
            cameraOffset = offsetGo.transform;
            xrOrigin.CameraFloorOffsetObject = offsetGo;

            var camGo = new GameObject("Main Camera");
            camGo.transform.SetParent(offsetGo.transform, false);
            camGo.tag = "MainCamera";
            vrCamera = camGo.AddComponent<Camera>();
            camGo.AddComponent<AudioListener>();

            var tpd = camGo.AddComponent<TrackedPoseDriver>();
            ConfigureCameraTrackedPose(tpd);
            xrOrigin.Camera = vrCamera;
        }

        // Roomscale floor tracking: the headset reports the player's real
        // height above the floor (~1.65 m). The scene rig used Device mode
        // with a 1.1176 m CameraYOffset on top of the origin's own 1.4487 m
        // height, which stacked the eyes to ~2.5 m. Floor mode zeroes the
        // offset and takes the height from the headset instead.
        xrOrigin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
        xrOrigin.CameraYOffset = 0f;

        // The rig stands ON the floor. Keep XZ exactly where it is (the
        // lobby already put the rig in the pavilion); only drop it to
        // ground level.
        Vector3 originPos = xrOrigin.transform.position;
        originPos.y = 0f;
        xrOrigin.transform.position = originPos;
    }

    private void SetupControllers()
    {
        if (cameraOffset == null) return;

        // 1. Left Hand Controller
        Transform leftTransform = cameraOffset.Find("LeftHand Controller");
        if (leftTransform == null)
        {
            leftControllerObj = new GameObject("LeftHand Controller");
            leftControllerObj.transform.SetParent(cameraOffset, false);
            leftControllerObj.transform.localPosition = new Vector3(-0.25f, -0.05f, 0.35f);
        }
        else
        {
            leftControllerObj = leftTransform.gameObject;
        }

        ConfigureController(leftControllerObj, true);

        // 2. Right Hand Controller
        Transform rightTransform = cameraOffset.Find("RightHand Controller");
        if (rightTransform == null)
        {
            rightControllerObj = new GameObject("RightHand Controller");
            rightControllerObj.transform.SetParent(cameraOffset, false);
            rightControllerObj.transform.localPosition = new Vector3(0.25f, -0.05f, 0.35f);
        }
        else
        {
            rightControllerObj = rightTransform.gameObject;
        }

        ConfigureController(rightControllerObj, false);
    }

    private void ConfigureController(GameObject controllerObj, bool isLeft)
    {
        // Tracked Pose Driver for 6DoF Touch Plus Controller tracking
        var tpd = controllerObj.GetComponent<TrackedPoseDriver>() ?? controllerObj.AddComponent<TrackedPoseDriver>();
        ConfigureControllerTrackedPose(tpd, isLeft);

        // Direct Interactor for realistic bat grabbing
        var direct = controllerObj.GetComponent<XRDirectInteractor>() ?? controllerObj.AddComponent<XRDirectInteractor>();
        var sphere = controllerObj.GetComponent<SphereCollider>() ?? controllerObj.AddComponent<SphereCollider>();
        sphere.isTrigger = true;
        sphere.radius = 0.12f;

        // Grip = hold the bat. The default XRI select input has no binding
        // (this project has no input action asset), so without this the
        // grip could never grab anything.
        direct.selectInput = CreateButtonReader(isLeft, "gripPressed", "grip");

        if (isLeft) leftDirectInteractor = direct;
        else rightDirectInteractor = direct;

        // Ray interactor: points at the WorldSpace lobby panels so the
        // player can press Guest / Walk Out while wearing the headset.
        // Trigger = click. Without this the pavilion buttons are only
        // clickable with a mouse.
        var ray = controllerObj.GetComponent<XRRayInteractor>() ?? controllerObj.AddComponent<XRRayInteractor>();
        ray.selectInput = CreateButtonReader(isLeft, "triggerPressed", "trigger");
        ray.enableUIInteraction = true;
        ray.maxRaycastDistance = 30f;

        // Visible ray. XRInteractorLineVisual finds the ray interactor and
        // the LineRenderer on this same GameObject by itself — but it only
        // GETS a LineRenderer, it never adds one, so add it here first.
        var line = controllerObj.GetComponent<LineRenderer>() ?? controllerObj.AddComponent<LineRenderer>();
        line.useWorldSpace = false;
        line.positionCount = 2;
        line.startWidth = 0.01f;
        line.endWidth = 0.01f;
        if (line.sharedMaterial == null)
        {
            var mat = new Material(Shader.Find("Sprites/Default"));
            mat.color = isLeft ? new Color(0.2f, 0.6f, 1f, 0.8f) : new Color(1f, 0.4f, 0.2f, 0.8f);
            line.sharedMaterial = mat;
        }
        controllerObj.GetComponent<XRInteractorLineVisual>() ?? controllerObj.AddComponent<XRInteractorLineVisual>();

        // Visual controller palm indicator
        Transform visual = controllerObj.transform.Find("ControllerVisual");
        if (visual == null)
        {
            var visGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            visGo.name = "ControllerVisual";
            visGo.transform.SetParent(controllerObj.transform, false);
            visGo.transform.localScale = new Vector3(0.06f, 0.04f, 0.08f);
            var col = visGo.GetComponent<Collider>();
            if (col != null) Destroy(col);

            var r = visGo.GetComponent<Renderer>();
            if (r != null)
            {
                r.material.color = isLeft ? new Color(0.2f, 0.6f, 1f, 0.8f) : new Color(1f, 0.4f, 0.2f, 0.8f);
            }
        }
    }

    /// <summary>
    /// Builds an XRI button reader bound directly to a controller button.
    /// The project has no input action asset, so the default XRI readers
    /// (InputActionReference mode, no reference assigned) would never fire.
    /// </summary>
    private static XRInputButtonReader CreateButtonReader(bool isLeft, string buttonPressed, string buttonValue)
    {
        string hand = isLeft ? "LeftHand" : "RightHand";
        var reader = new XRInputButtonReader("Select", inputSourceMode: XRInputButtonReader.InputSourceMode.InputAction);
        reader.inputActionPerformed = new InputAction("Select", InputActionType.Button, $"<XRController>{{{hand}}}/{buttonPressed}");
        reader.inputActionValue = new InputAction("Select Value", InputActionType.Value, $"<XRController>{{{hand}}}/{buttonValue}");
        return reader;
    }

    private void ConfigureCameraTrackedPose(TrackedPoseDriver tpd)
    {
        tpd.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
        tpd.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;
        tpd.positionInput = new InputActionProperty(new InputAction("Position", InputActionType.Value, "<XRHMD>/centerEyePosition"));
        tpd.rotationInput = new InputActionProperty(new InputAction("Rotation", InputActionType.Value, "<XRHMD>/centerEyeRotation"));
    }

    private void ConfigureControllerTrackedPose(TrackedPoseDriver tpd, bool isLeft)
    {
        string hand = isLeft ? "LeftHand" : "RightHand";
        tpd.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
        tpd.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;
        tpd.positionInput = new InputActionProperty(new InputAction("Position", InputActionType.Value, $"<XRController>{{{hand}}}/devicePosition"));
        tpd.rotationInput = new InputActionProperty(new InputAction("Rotation", InputActionType.Value, $"<XRController>{{{hand}}}/deviceRotation"));
    }

    #endregion

    #region VR readiness diagnostics

    /// <summary>
    /// Logs a one-line verdict about whether immersive VR is actually
    /// running. This is the difference between "the headset shows the game
    /// in VR" and "the headset shows a flat desktop mirror": without an XR
    /// loader (Project Settings &gt; XR Plug-in Management) no XR display
    /// subsystem ever starts, and until now that failed silently. The
    /// verdict is re-checked once a second and logged only when it changes.
    /// </summary>
    private void LogVRReadiness()
    {
        var displays = new List<XRDisplaySubsystem>();
        SubsystemManager.GetSubsystems(displays);
        bool displayRunning = false;
        foreach (var d in displays)
        {
            if (d != null && d.running) { displayRunning = true; break; }
        }

        string loaderName = "NONE";
        var generalSettings = XRGeneralSettings.Instance;
        if (generalSettings != null && generalSettings.Manager != null && generalSettings.Manager.activeLoader != null)
            loaderName = generalSettings.Manager.activeLoader.name;

        var head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
        var left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);

        IsImmersiveVRActive = displayRunning && head.isValid;

        string verdict = IsImmersiveVRActive
            ? "IMMERSIVE VR RUNNING"
            : "DESKTOP MIRROR ONLY (no XR display running)";
        string line = $"[MetaQuestVR] VR status: {verdict} | loader={loaderName} | displayRunning={displayRunning} | HMD={head.isValid} | leftController={left.isValid} | rightController={right.isValid}";
        if (line != lastReadinessVerdict)
        {
            lastReadinessVerdict = line;
            Debug.Log(line);
            if (!IsImmersiveVRActive)
            {
                Debug.LogWarning("[MetaQuestVR] XR is NOT initialized. In Unity: Meta Quest menu > 'Enable OpenXR for PC VR (Standalone)', then press Play with Meta Quest Link running. Until then the headset only mirrors the desktop view.");
            }
        }

        // When VR comes alive mid-session, make sure the headset is looking
        // through the VR batsman camera, not a flat stadium camera.
        if (IsImmersiveVRActive && !wasImmersiveVRActive && CameraSwitcher.Instance != null)
            CameraSwitcher.Instance.ActivateCamera(0);
        wasImmersiveVRActive = IsImmersiveVRActive;

        if (IsImmersiveVRActive && !xrUIInputInstalled)
            SetupXRUIInput();
    }

    /// <summary>
    /// Swaps the scene EventSystem's input module for XRI's XRUIInputModule
    /// once XR is actually running, so controller rays can click the
    /// WorldSpace lobby buttons. XRUIInputModule also forwards mouse input,
    /// so the PC fallback keeps working. Only done when XR is running: on a
    /// PC without a headset the existing module stays untouched.
    /// </summary>
    private void SetupXRUIInput()
    {
        var eventSystem = FindFirstObjectByType<EventSystem>();
        if (eventSystem == null) return;
        if (eventSystem.GetComponent<XRUIInputModule>() != null) { xrUIInputInstalled = true; return; }

        var oldModule = eventSystem.GetComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
        if (oldModule != null) oldModule.enabled = false;
        eventSystem.gameObject.AddComponent<XRUIInputModule>();
        xrUIInputInstalled = true;
        Debug.Log("[MetaQuestVR] XRUIInputModule installed: controller rays can now click lobby buttons.");
    }

    #endregion

    #region Cricket Bat Grab & Dual-Handed Setup

    private void SetupCricketBatInteraction()
    {
        if (cricketBat == null)
        {
            var snap = FindFirstObjectByType<SnapSceneBatToHand>();
            if (snap != null && snap.batInstance != null) cricketBat = snap.batInstance;
            if (cricketBat == null) cricketBat = GameObject.Find("CricketBat") ?? GameObject.Find("bat");
        }

        if (cricketBat == null)
        {
            Debug.LogWarning("[MetaQuestVR] Cricket bat not found in scene. Bat interaction deferred.");
            return;
        }

        // Rigidbody setup for authentic kinematic swing physics
        var rb = cricketBat.GetComponent<Rigidbody>() ?? cricketBat.AddComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;
        rb.detectCollisions = true;

        // Create Handle Attach Transform (positioned exactly where palms grip the willow handle)
        Transform existingAttach = cricketBat.transform.Find("VR_BatHandleAttach");
        if (existingAttach == null)
        {
            var attachGo = new GameObject("VR_BatHandleAttach");
            attachGo.transform.SetParent(cricketBat.transform, false);
            // Position along the handle: offset ~0.35m up along local Y/Z depending on bat orientation
            attachGo.transform.localPosition = new Vector3(0f, 0.35f, 0f);
            attachGo.transform.localRotation = Quaternion.Euler(0f, 0f, 0f);
            batHandleAttach = attachGo.transform;
        }
        else
        {
            batHandleAttach = existingAttach;
        }

        // XRGrabInteractable with dual-handed selection
        batGrabInteractable = cricketBat.GetComponent<XRGrabInteractable>() ?? cricketBat.AddComponent<XRGrabInteractable>();
        batGrabInteractable.attachTransform = batHandleAttach;
        batGrabInteractable.trackPosition = true;
        batGrabInteractable.trackRotation = true;
        batGrabInteractable.movementType = XRBaseInteractable.MovementType.Kinematic;
        batGrabInteractable.throwOnDetach = false;
        batGrabInteractable.selectMode = InteractableSelectMode.Multiple; // Allows real two-handed cricket grip!

        // Hook grab events
        batGrabInteractable.selectEntered.AddListener((args) =>
        {
            Debug.Log($"[MetaQuestVR] Bat grabbed by: {args.interactorObject.transform.name}");
            TriggerBatHaptics(0.6f, 0.1f);
        });

        batGrabInteractable.selectExited.AddListener((args) =>
        {
            Debug.Log("[MetaQuestVR] Bat released from VR grip.");
        });

        Debug.Log("[MetaQuestVR] Cricket Bat fully configured with Meta Quest 3 dual-handed grip!");
    }

    #endregion

    #region Haptic Feedback (Meta Quest Touch Plus)

    /// <summary>
    /// Sends a crisp physical haptic vibration pulse to the Meta Quest Touch Plus controller(s).
    /// Called when the bat blade strikes a 140+ km/h delivery or blocks a ball.
    /// </summary>
    public void TriggerBatHaptics(float amplitude = 0.85f, float duration = 0.15f)
    {
        // 1. Direct hardware pulse via Unity XR InputDevices (universal across OpenXR and Oculus)
        var rightHand = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        if (rightHand.isValid)
        {
            rightHand.SendHapticImpulse(0u, Mathf.Clamp01(amplitude), duration);
        }

        var leftHand = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        if (leftHand.isValid)
        {
            leftHand.SendHapticImpulse(0u, Mathf.Clamp01(amplitude), duration);
        }

        // 2. Also pulse any interactor currently selecting the bat
        if (batGrabInteractable != null && batGrabInteractable.isSelected)
        {
            foreach (var interactor in batGrabInteractable.interactorsSelecting)
            {
                if (interactor is XRBaseInputInteractor inputInteractor)
                {
                    inputInteractor.SendHapticImpulse(Mathf.Clamp01(amplitude), duration);
                }
            }
        }
    }

    #endregion

    #region Stance Alignment & Roomscale Recenter

    /// <summary>
    /// Recenters the VR camera directly in the batting stance box on the popping crease.
    /// </summary>
    public void AlignPlayerToCrease()
    {
        if (xrOrigin == null) return;

        var strikerStumps = GameObject.Find("stumps batsman side") ?? GameObject.Find("StumpTarget");
        Vector3 creasePos = new Vector3(-13.3f, 0f, 2.1f);

        if (strikerStumps != null)
        {
            // Position 1.2 meters in front of stumps facing down the pitch
            creasePos = strikerStumps.transform.position + new Vector3(1.2f, 0f, 0f);
        }

        xrOrigin.transform.position = creasePos;

        // Orient facing toward the bowler stumps
        var bowlerStumps = GameObject.Find("Stumps baller side") ?? GameObject.Find("CreaseTarget") ?? GameObject.Find("Bowler");
        if (bowlerStumps != null)
        {
            Vector3 lookDir = bowlerStumps.transform.position - creasePos;
            lookDir.y = 0f;
            if (lookDir.sqrMagnitude > 0.01f)
            {
                xrOrigin.transform.rotation = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
            }
        }

        Debug.Log($"[MetaQuestVR] Player batting stance recentered at crease: {creasePos}");
    }

    private void HandleRecenterInput()
    {
        // Primary button (A on Right controller, X on Left controller) or 'R' key on PC
        bool recenterPressed = false;

        if (Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
            recenterPressed = true;

        var rightDevice = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        if (rightDevice.isValid && rightDevice.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primaryButton, out bool btn) && btn)
            recenterPressed = true;

        if (recenterPressed)
        {
            AlignPlayerToCrease();
            TriggerBatHaptics(0.4f, 0.08f);
        }
    }

    #endregion

    #region Quest 3 & 3S Performance Optimizations

    private void ApplyQuest3Optimizations()
    {
        // Target 90 FPS on Snapdragon XR2 Gen 2
        Application.targetFrameRate = (int)targetRefreshRate;
        QualitySettings.vSyncCount = 0;

        // Query display subsystems for high refresh rate negotiation (90Hz / 120Hz)
        var displays = new List<XRDisplaySubsystem>();
        SubsystemManager.GetSubsystems(displays);
        foreach (var disp in displays)
        {
            if (disp != null && disp.running)
            {
                disp.TryGetDisplayRefreshRate(out float rate);
                Debug.Log($"[MetaQuestVR] Active XR Display Refresh Rate: {rate} Hz");

                // If headset supports 90Hz / 120Hz, request optimal refresh rate
                if (disp.TryGetAvailableDisplayRefreshRates(out var rates))
                {
                    foreach (var r in rates)
                    {
                        if (Mathf.Approximately(r, targetRefreshRate))
                        {
                            disp.TryRequestDisplayRefreshRate(r);
                            Debug.Log($"[MetaQuestVR] Requested {r} Hz display mode on Meta Quest.");
                            break;
                        }
                    }
                }
            }
        }
    }

    #endregion
}
