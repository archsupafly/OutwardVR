using UnityEngine;
using System.IO;
using OutwardVR.body;
using System.Linq;

namespace OutwardVR
{
    public static class HideBodyManager
    {
        private static readonly string[] HIDE_TARGETS = {
            "mbody0", "mbody", "armor_", "backpack", "cape_",
            "foot_", "leg_", "torso_"
        };

        private static GameObject leftGlovePrefab;
        private static GameObject rightGlovePrefab;

        private static GameObject leftGloveInstance;
        private static GameObject rightGloveInstance;

        private static Character localCharacter;
        private static bool Initialized = false;

        public static void Initialize(Character character)
        {
            if (!character.IsLocalPlayer || Initialized)
                return;

            localCharacter = character;
            Initialized = true;

            Transform visualRoot = character.Visuals?.transform;
            if (visualRoot == null) return;

            // Hide body parts
            foreach (Transform child in visualRoot.GetComponentsInChildren<Transform>(true))
            {
                string lowerName = child.name.ToLower();
                if (HIDE_TARGETS.Any(target => lowerName.Contains(target)))
                {
                    child.gameObject.SetActive(false);
                }
            }

            // Load glove asset bundle
            string bundlePath = Path.Combine(BepInEx.Paths.PluginPath, "vrgloves.bundle");
            var bundle = AssetBundle.LoadFromFile(bundlePath);
            if (bundle == null)
            {
                Debug.Log("VRGloves: Asset bundle not found.");
                return;
            }

            leftGlovePrefab = bundle.LoadAsset<GameObject>("LeftGlove");
            rightGlovePrefab = bundle.LoadAsset<GameObject>("RightGlove");

            if (leftGlovePrefab == null || rightGlovePrefab == null)
            {
                Debug.Log("VRGloves: Glove prefabs not found in bundle.");
                return;
            }

            // Attach to actual tracked hand targets from ArmIK
            var armIKs = character.GetComponentsInChildren<ArmIK>(true);
            foreach (var arm in armIKs)
            {
                if (arm.name.ToLower().Contains("left"))
                {
                    leftGloveInstance = Object.Instantiate(leftGlovePrefab, arm.transform, false);
                }
                else if (arm.name.ToLower().Contains("right"))
                {
                    rightGloveInstance = Object.Instantiate(rightGlovePrefab, arm.transform, false);
                }
            }

            UpdateGloveVisibility();
        }

        public static void UpdateGloveVisibility()
        {
            if (!Initialized || localCharacter == null)
                return;

            var mainWeapon = localCharacter.CurrentWeapon;
            var offHandWeapon = localCharacter.LeftHandWeapon;

            bool hasTwoHanded = mainWeapon != null && mainWeapon.TwoHanded;
            bool hasRight = mainWeapon != null;
            bool hasLeft = offHandWeapon != null;

            bool showLeft = !hasLeft && !hasTwoHanded;
            bool showRight = !hasRight && !hasTwoHanded;

            if (leftGloveInstance != null)
                leftGloveInstance.SetActive(showLeft);
            if (rightGloveInstance != null)
                rightGloveInstance.SetActive(showRight);
        }
    }
}