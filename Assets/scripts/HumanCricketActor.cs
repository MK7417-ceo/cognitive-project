using UnityEngine;
using System.Collections.Generic;

/// <summary>Creates a stationary human visual from the scene's humanoid bowler.</summary>
public static class HumanCricketActor
{
    public static GameObject Create(BowlingManager template, string actorName, Vector3 position, Quaternion rotation)
    {
        if (template == null || template.animator == null)
        {
            Debug.LogError($"HumanCricketActor: cannot create {actorName}; no humanoid bowler template is available.");
            return null;
        }

        GameObject actor = Object.Instantiate(template.gameObject, position, rotation);
        actor.name = actorName;

        // Remove BowlingManager, RunUpController, and BallThrower from fielders/umpires.
        // This ensures they are NEVER treated as bowlers by OverManager and NEVER play bowling actions!
        foreach (var bm in actor.GetComponentsInChildren<BowlingManager>(true))
            Object.DestroyImmediate(bm);
        foreach (var rc in actor.GetComponentsInChildren<RunUpController>(true))
            Object.DestroyImmediate(rc);
        foreach (var bt in actor.GetComponentsInChildren<BallThrower>(true))
            Object.DestroyImmediate(bt);

        foreach (MonoBehaviour script in actor.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (script != null && !(script is DynamicFielder) && !(script is WicketKeeper) && !(script is Umpire3DSystem))
                script.enabled = false;
        }

        foreach (Collider collider in actor.GetComponentsInChildren<Collider>(true))
        {
            if (collider != null) collider.enabled = false;
        }

        foreach (Rigidbody body in actor.GetComponentsInChildren<Rigidbody>(true))
        {
            if (body == null) continue;
            body.isKinematic = true;
            body.useGravity = false;
            body.detectCollisions = false;
        }

        foreach (Camera childCamera in actor.GetComponentsInChildren<Camera>(true))
            if (childCamera != null) childCamera.enabled = false;

        foreach (AudioListener listener in actor.GetComponentsInChildren<AudioListener>(true))
            if (listener != null) listener.enabled = false;

        actor.SetActive(true);

        Animator[] animators = actor.GetComponentsInChildren<Animator>(true);
        foreach (Animator animator in animators)
        {
            if (animator == null) continue;
            animator.applyRootMotion = false;

            // Permanently lock fielder/umpire to StandIdle animation
            if (animator.runtimeAnimatorController != null)
            {
                var overrideCtrl = new AnimatorOverrideController(animator.runtimeAnimatorController);
                AnimationClip standIdleClip = null;
                foreach (var clip in overrideCtrl.animationClips)
                {
                    if (clip != null && clip.name.Contains("Idle"))
                    {
                        standIdleClip = clip;
                        break;
                    }
                }
                if (standIdleClip == null && overrideCtrl.animationClips.Length > 0)
                {
                    standIdleClip = overrideCtrl.animationClips[0];
                }

                if (standIdleClip != null)
                {
                    var overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                    foreach (var clip in overrideCtrl.animationClips)
                    {
                        if (clip != null)
                            overrides.Add(new KeyValuePair<AnimationClip, AnimationClip>(clip, standIdleClip));
                    }
                    overrideCtrl.ApplyOverrides(overrides);
                    animator.runtimeAnimatorController = overrideCtrl;
                }
            }

            animator.Rebind();
            animator.Play("StandIdle", 0, Random.Range(0f, 1f));
            animator.enabled = true;
        }

        return actor;
    }
}
