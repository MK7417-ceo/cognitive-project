using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Makes the cricket bat physically grabbable with Meta Quest Touch Plus controllers.
/// Supports true two-handed batting grip (top hand and bottom hand), handle attach alignment,
/// and smooth return to the batsman stance if detached.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class BatVRGrab : MonoBehaviour
{
    private XRGrabInteractable grab;
    private Rigidbody rb;
    private Transform defaultHolder;

    void Start()
    {
        rb = GetComponent<Rigidbody>();
        if (rb != null)
        {
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.detectCollisions = true;
        }

        defaultHolder = transform.parent;

        grab = GetComponent<XRGrabInteractable>() ?? gameObject.AddComponent<XRGrabInteractable>();
        grab.trackPosition = true;
        grab.trackRotation = true;
        grab.movementType = XRBaseInteractable.MovementType.Kinematic;
        grab.throwOnDetach = false;
        grab.attachEaseInTime = 0.10f;
        grab.selectMode = InteractableSelectMode.Multiple; // Real two-handed cricket grip!

        // Create or locate handle attach transform
        Transform attach = transform.Find("VR_BatHandleAttach");
        if (attach == null)
        {
            var attachGo = new GameObject("VR_BatHandleAttach");
            attachGo.transform.SetParent(transform, false);
            attachGo.transform.localPosition = new Vector3(0f, 0.35f, 0f);
            attach = attachGo.transform;
        }
        grab.attachTransform = attach;

        grab.selectExited.AddListener(OnBatReleased);
        grab.selectEntered.AddListener((args) =>
        {
            MetaQuestVRManager.Instance?.TriggerBatHaptics(0.6f, 0.08f);
        });

        Debug.Log("BatVRGrab: Cricket bat configured for Meta Quest 3 dual-handed grip.");
    }

    private void OnBatReleased(SelectExitEventArgs args)
    {
        // When not held by any VR hand, snap back to where the bat belongs:
        // the tracked VR right hand when a headset is present, otherwise the
        // scene batsman's BatHolder (PC fallback). FixBatAndAttachToHand
        // re-does the scale/stance pose for that holder.
        if (grab != null && !grab.isSelected)
        {
            var snap = FindFirstObjectByType<SnapSceneBatToHand>();
            if (snap != null)
            {
                snap.FixBatAndAttachToHand();
            }
            else if (defaultHolder != null)
            {
                transform.SetParent(defaultHolder, false);
                transform.localPosition = Vector3.zero;
                transform.localRotation = Quaternion.identity;
            }
        }
    }
}
