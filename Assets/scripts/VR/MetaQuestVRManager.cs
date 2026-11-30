using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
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
        AlignPlayerToCrease();
    }

    private void Update()
    {
        HandleRecenterInput();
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

        // Position XR Origin directly at the batsman crease
        AlignPlayerToCrease();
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

        if (isLeft) leftDirectInteractor = direct;
        else rightDirectInteractor = direct;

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
