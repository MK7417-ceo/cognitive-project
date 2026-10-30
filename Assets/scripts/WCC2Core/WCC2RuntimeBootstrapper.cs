using UnityEngine;
using System.Collections;
using System.Collections.Generic;

namespace WCC2.Core
{
    /// <summary>
    /// Automatically initializes and binds the WCC2 match ecosystem in the scene.
    /// Runs seamlessly on Play mode even if components are not pre-baked into the scene hierarchy.
    /// </summary>
    public class WCC2RuntimeBootstrapper : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBootstrap()
        {
            var existing = FindAnyObjectByType<WCC2RuntimeBootstrapper>();
            if (existing != null) return;

            var bootstrapperGo = new GameObject("WCC2_RuntimeBootstrapper");
            bootstrapperGo.AddComponent<WCC2RuntimeBootstrapper>();
            DontDestroyOnLoad(bootstrapperGo);
        }

        private MatchController matchController;
        private FieldManager fieldManager;
        private DRSHawkEyeSystem drsSystem;
        private BattingController battingController;
        private AIBowlerController aiBowlerController;

        private void Start()
        {
            StartCoroutine(SetupWCC2HierarchyRoutine());
        }

        private IEnumerator SetupWCC2HierarchyRoutine()
        {
            // Wait 1 frame so scene GameObjects (batsman, bowler, stumps) complete Awake/Start
            yield return null;

            Debug.Log("[WCC2 Bootstrapper] Initializing WCC2 Match Ecosystem...");

            // 1. Find or create WCC2_MatchManager GameObject
            GameObject managerGo = GameObject.Find("WCC2_MatchManager");
            if (managerGo == null)
            {
                managerGo = new GameObject("WCC2_MatchManager");
            }

            matchController = managerGo.GetComponent<MatchController>() ?? managerGo.AddComponent<MatchController>();
            fieldManager = managerGo.GetComponent<FieldManager>() ?? managerGo.AddComponent<FieldManager>();
            drsSystem = managerGo.GetComponent<DRSHawkEyeSystem>() ?? managerGo.AddComponent<DRSHawkEyeSystem>();

            // 2. Locate Striker Stumps and Bowler Stumps
            Transform strikerStumps = FindStrikerStumps();
            Transform bowlerStumps = FindBowlerStumps();

            // Set references on FieldManager via reflection/fields
            if (fieldManager != null)
            {
                SetPrivateField(fieldManager, "strikerStumps", strikerStumps);
                SetPrivateField(fieldManager, "bowlerStumps", bowlerStumps);
            }

            // Set references on DRSHawkEyeSystem
            if (drsSystem != null)
            {
                SetPrivateField(drsSystem, "strikerStumps", strikerStumps);
            }

            // 3. Locate Batsman and attach BattingController
            GameObject batsmanGo = FindBatsmanGameObject();
            if (batsmanGo != null)
            {
                battingController = batsmanGo.GetComponent<BattingController>() ?? batsmanGo.AddComponent<BattingController>();
                Animator anim = batsmanGo.GetComponentInChildren<Animator>();
                Transform batHand = FindBatImpactTransform(batsmanGo);

                SetPrivateField(battingController, "batsmanAnimator", anim);
                SetPrivateField(battingController, "batImpactTransform", batHand);
                SetPrivateField(battingController, "poppingCreaseMarker", strikerStumps);

                matchController.strikerBatsman = battingController;

                // Wire BattingController shot events to MatchController
                battingController.OnShotPlayed += (result) =>
                {
                    matchController.RecordShotOutcome(result);
                };

                Debug.Log($"[WCC2 Bootstrapper] Striker Batsman linked: '{batsmanGo.name}' with BattingController.");
            }

            // 4. Locate Bowler and attach AIBowlerController
            GameObject bowlerGo = FindActiveBowlerGameObject();
            if (bowlerGo != null)
            {
                aiBowlerController = bowlerGo.GetComponent<AIBowlerController>() ?? bowlerGo.AddComponent<AIBowlerController>();
                Animator anim = bowlerGo.GetComponentInChildren<Animator>();
                Transform handRelease = bowlerGo.transform;

                SetPrivateField(aiBowlerController, "bowlerAnimator", anim);
                SetPrivateField(aiBowlerController, "batsmanStumps", strikerStumps);
                SetPrivateField(aiBowlerController, "handReleaseTransform", handRelease);

                matchController.activeBowler = aiBowlerController;
                Debug.Log($"[WCC2 Bootstrapper] Active Bowler linked: '{bowlerGo.name}' with AIBowlerController.");
            }

            matchController.fieldManager = fieldManager;

            // 5. Connect MatchController events to HUD & Broadcast Messages
            matchController.OnScoreUpdated += HandleScoreUpdated;
            matchController.OnBroadcastBanner += HandleBroadcastBanner;

            Debug.Log("[WCC2 Bootstrapper] WCC2_MatchManager fully linked and operational!");

            // 6. Initiate first delivery sequence
            yield return new WaitForSeconds(0.5f);
            if (matchController != null)
            {
                matchController.PrepareNextDelivery();
            }
        }

        private void Update()
        {
            // Continuously verify and bind active live ball
            if (matchController != null && (matchController.activeBall == null || matchController.activeBall.Phase == BallPhase.Dead))
            {
                var ballGo = BallThrower.ActiveMatchBall;
                if (ballGo != null)
                {
                    var ballCtrl = ballGo.GetComponent<BallController>() ?? ballGo.AddComponent<BallController>();
                    matchController.activeBall = ballCtrl;
                    if (battingController != null)
                    {
                        battingController.BindIncomingBall(ballCtrl);
                    }
                }
            }
        }

        private void HandleScoreUpdated(int runs, int wickets, int overs, int balls)
        {
            if (CricketBroadcastHUD.Instance != null)
            {
                CricketBroadcastHUD.Instance.UpdateScore(runs, wickets, balls, matchController.totalOvers, runs, (overs * 6) + balls, "FAST BOWLER", 142f);
            }
        }

        private void HandleBroadcastBanner(string text, Color color)
        {
            if (CricketMatchManager.Instance != null)
            {
                CricketMatchManager.Instance.ShowMessage(text, color, 3.0f);
            }
        }

        private Transform FindStrikerStumps()
        {
            var go = GameObject.Find("stumps batsman side") ?? GameObject.Find("Stumps");
            if (go != null) return go.transform;

            var anyStump = FindAnyObjectByType<PhysicalStumps>();
            return anyStump != null ? anyStump.transform : null;
        }

        private Transform FindBowlerStumps()
        {
            var go = GameObject.Find("Stumps baller side");
            return go != null ? go.transform : null;
        }

        private GameObject FindBatsmanGameObject()
        {
            var striker = GameObject.Find("batsman") ?? GameObject.Find("Virat Kohli");
            if (striker != null) return striker;

            var pms = FindObjectsByType<PlayerMovement>(FindObjectsInactive.Exclude);
            foreach (var p in pms)
            {
                if (p != null && p.gameObject.name != "NonStrikerBatter" && !p.gameObject.name.Contains("NonStriker"))
                {
                    return p.gameObject;
                }
            }
            return null;
        }

        private GameObject FindActiveBowlerGameObject()
        {
            // First check currently active bowler in hierarchy
            var activeBms = FindObjectsByType<BowlingManager>(FindObjectsInactive.Exclude);
            foreach (var bm in activeBms)
            {
                if (bm != null && !bm.name.StartsWith("Fielder") && !bm.name.StartsWith("Umpire") && !bm.name.StartsWith("WicketKeeper"))
                    return bm.gameObject;
            }

            // Fallback: look through all bowlers and enable the first authentic bowler
            var allBms = FindObjectsByType<BowlingManager>(FindObjectsInactive.Include);
            foreach (var bm in allBms)
            {
                if (bm != null && !bm.name.StartsWith("Fielder") && !bm.name.StartsWith("Umpire") && !bm.name.StartsWith("WicketKeeper"))
                {
                    bm.gameObject.SetActive(true);
                    return bm.gameObject;
                }
            }

            var go = GameObject.Find("Right arm fast bowler") ?? GameObject.Find("CricketBowlerModel") ?? GameObject.Find("Bowler");
            if (go != null) go.SetActive(true);
            return go;
        }

        private Transform FindBatImpactTransform(GameObject batsman)
        {
            var batFinder = batsman.GetComponentInChildren<Collider>();
            if (batFinder != null) return batFinder.transform;

            return batsman.transform;
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            if (target == null) return;
            var field = target.GetType().GetField(fieldName, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public);
            if (field != null)
            {
                field.SetValue(target, value);
            }
        }
    }
}

