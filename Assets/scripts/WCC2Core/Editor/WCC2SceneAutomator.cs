#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEditor.SceneManagement;

namespace WCC2.Core.Editor
{
    public static class WCC2SceneAutomator
    {
        [MenuItem("WCC2/Setup WCC2 Match Manager in Scene")]
        public static void SetupSceneHierarchy()
        {
            Debug.Log("[WCC2 Automator] Starting WCC2 Hierarchy Setup in Scene...");

            var scene = EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity", OpenSceneMode.Single);

            // 1. Create or Find WCC2_MatchManager
            GameObject matchManagerGo = GameObject.Find("WCC2_MatchManager");
            if (matchManagerGo == null)
            {
                matchManagerGo = new GameObject("WCC2_MatchManager");
                Undo.RegisterCreatedObjectUndo(matchManagerGo, "Create WCC2_MatchManager");
            }

            MatchController matchController = matchManagerGo.GetComponent<MatchController>();
            if (matchController == null)
                matchController = Undo.AddComponent<MatchController>(matchManagerGo);

            FieldManager fieldManager = matchManagerGo.GetComponent<FieldManager>();
            if (fieldManager == null)
                fieldManager = Undo.AddComponent<FieldManager>(matchManagerGo);

            DRSHawkEyeSystem drsSystem = matchManagerGo.GetComponent<DRSHawkEyeSystem>();
            if (drsSystem == null)
                drsSystem = Undo.AddComponent<DRSHawkEyeSystem>(matchManagerGo);

            // 2. Locate Stumps
            Transform strikerStumps = FindStrikerStumps();
            Transform bowlerStumps = FindBowlerStumps();

            SerializedObject fieldManagerSO = new SerializedObject(fieldManager);
            if (strikerStumps != null)
                fieldManagerSO.FindProperty("strikerStumps").objectReferenceValue = strikerStumps;
            if (bowlerStumps != null)
                fieldManagerSO.FindProperty("bowlerStumps").objectReferenceValue = bowlerStumps;
            fieldManagerSO.ApplyModifiedProperties();

            SerializedObject drsSO = new SerializedObject(drsSystem);
            if (strikerStumps != null)
                drsSO.FindProperty("strikerStumps").objectReferenceValue = strikerStumps;
            drsSO.ApplyModifiedProperties();

            // 3. Locate Batsman and attach BattingController
            GameObject batsmanGo = FindBatsman();
            BattingController battingController = null;
            if (batsmanGo != null)
            {
                battingController = batsmanGo.GetComponent<BattingController>();
                if (battingController == null)
                    battingController = Undo.AddComponent<BattingController>(batsmanGo);

                SerializedObject battingSO = new SerializedObject(battingController);
                Animator anim = batsmanGo.GetComponentInChildren<Animator>();
                if (anim != null)
                    battingSO.FindProperty("batsmanAnimator").objectReferenceValue = anim;
                if (strikerStumps != null)
                    battingSO.FindProperty("poppingCreaseMarker").objectReferenceValue = strikerStumps;
                battingSO.ApplyModifiedProperties();
            }

            // 4. Locate Bowler and attach AIBowlerController
            GameObject bowlerGo = FindBowler();
            AIBowlerController bowlerController = null;
            if (bowlerGo != null)
            {
                bowlerController = bowlerGo.GetComponent<AIBowlerController>();
                if (bowlerController == null)
                    bowlerController = Undo.AddComponent<AIBowlerController>(bowlerGo);

                SerializedObject bowlerSO = new SerializedObject(bowlerController);
                Animator anim = bowlerGo.GetComponentInChildren<Animator>();
                if (anim != null)
                    bowlerSO.FindProperty("bowlerAnimator").objectReferenceValue = anim;
                if (strikerStumps != null)
                    bowlerSO.FindProperty("batsmanStumps").objectReferenceValue = strikerStumps;
                bowlerSO.FindProperty("handReleaseTransform").objectReferenceValue = bowlerGo.transform;
                bowlerSO.ApplyModifiedProperties();
            }

            // 5. Link References on MatchController
            SerializedObject matchSO = new SerializedObject(matchController);
            if (battingController != null)
                matchSO.FindProperty("strikerBatsman").objectReferenceValue = battingController;
            if (bowlerController != null)
                matchSO.FindProperty("activeBowler").objectReferenceValue = bowlerController;
            matchSO.FindProperty("fieldManager").objectReferenceValue = fieldManager;
            matchSO.ApplyModifiedProperties();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[WCC2 Automator] SUCCESS! WCC2_MatchManager hierarchy created, linked, and saved.");
        }

        private static Transform FindStrikerStumps()
        {
            var go = GameObject.Find("stumps batsman side") ?? GameObject.Find("Stumps");
            return go != null ? go.transform : null;
        }

        private static Transform FindBowlerStumps()
        {
            var go = GameObject.Find("Stumps baller side");
            return go != null ? go.transform : null;
        }

        private static GameObject FindBatsman()
        {
            var striker = GameObject.Find("batsman") ?? GameObject.Find("Virat Kohli");
            if (striker != null) return striker;

            var pms = Object.FindObjectsByType<PlayerMovement>(FindObjectsInactive.Exclude);
            foreach (var p in pms)
            {
                if (p != null && p.gameObject.name != "NonStrikerBatter" && !p.gameObject.name.Contains("NonStriker"))
                    return p.gameObject;
            }
            return null;
        }

        private static GameObject FindBowler()
        {
            var activeBms = Object.FindObjectsByType<BowlingManager>(FindObjectsInactive.Exclude);
            foreach (var bm in activeBms)
            {
                if (bm != null && !bm.name.StartsWith("Fielder") && !bm.name.StartsWith("Umpire") && !bm.name.StartsWith("WicketKeeper"))
                    return bm.gameObject;
            }

            var allBms = Object.FindObjectsByType<BowlingManager>(FindObjectsInactive.Include);
            foreach (var bm in allBms)
            {
                if (bm != null && !bm.name.StartsWith("Fielder") && !bm.name.StartsWith("Umpire") && !bm.name.StartsWith("WicketKeeper"))
                {
                    bm.gameObject.SetActive(true);
                    return bm.gameObject;
                }
            }

            return GameObject.Find("Right arm fast bowler") ?? GameObject.Find("CricketBowlerModel") ?? GameObject.Find("Bowler");
        }
    }
}
#endif

