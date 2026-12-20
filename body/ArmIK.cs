using OutwardVR.input;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.TextCore;
using Valve.VR;
using Valve.VR.Extras;
using static MapMagic.ObjectPool;

namespace OutwardVR.body
{
    public class ArmIK : MonoBehaviour
    {

        /// <summary>
        /// Chain length of bones
        /// </summary>
        public int ChainLength = 2;

        /// <summary>
        /// Target the chain should bent to
        /// </summary>
        public Transform Target;
        public Transform Pole;

        /// <summary>
        /// Solver iterations per update
        /// </summary>
        [Header("Solver Parameters")]
        public int Iterations = 5;

        /// <summary>
        /// Distance when the solver stops
        /// </summary>
        public float Delta = 0.001f;

        /// <summary>
        /// Strength of going back to the start position.
        /// </summary>
        [Range(0, 1)]
        public float SnapBackStrength = 1f;


        protected float[] BonesLength; //Target to Origin
        protected float CompleteLength;
        protected Transform[] Bones;
        protected Vector3[] Positions;
        protected Vector3[] StartDirectionSucc;
        protected Quaternion[] StartRotationBone;
        protected Quaternion StartRotationTarget;
        protected Transform Root;
        private GameObject[] fingers;
        private Vector3 twoHandOffset;

        private bool isLeftHand = false;
        private bool twoHanded = false;

        private Character character;

        // ====== Body-hide internals ======
        private Transform _visualRoot;
        private int _lastVisualsHash = 0;
        private float _nextHideSweepAt = 0f;

        // Prefixes/names we want to hide (match is case-insensitive "contains")
        private static readonly string[] HIDE_TARGETS = new[]
        {
            "body",     // base nude body
            "mbody0",     // base nude body
            "mbody",      // fallback
            "torso_",     // shirts/robes
            "leg_",       // pants
            "foot_",      // boots
            "armor_",     // most armor pieces
            "cape_",      // capes
            "backpack",   // backpack meshes (optional: comment out if you want backpacks visible)
            "3000"        // many armor renderers are named like 3000xxx_...
        };

        // Things we should NEVER hide (weapon slots, particles on weapons, etc.)
        private static readonly string[] ALWAYS_KEEP = new[]
        {
            "weapon", "hand", "handslot", "lantern", "sheathe", "quiver",
            "trail", "itemhighlight", "vfx", "sword", "bow", "arrow", "spear", "mace", "axe"
        };

        // ===== VR gloves (super-minimal) =====
        private GameObject _gloveL, _gloveR;
        private static bool _gloveBundleTried = false;
        private static GameObject _glovePrefabL, _glovePrefabR;

        // optional per-model offsets (keep zero if your bundle is already aligned)
        private static readonly Vector3 GLOVE_L_POS = new Vector3(0f, 0f, 0f);
        private static readonly Vector3 GLOVE_R_POS = new Vector3(0.025f, 0f, 0f);
        private static readonly Vector3 GLOVE_L_ROT = new Vector3(270f, 180f, 0f); 
        private static readonly Vector3 GLOVE_R_ROT = new Vector3(270f, 180f, 0f);
        private static readonly Vector3 GLOVE_SCALE = Vector3.one;




        // Start is called before the first frame update
        void Awake()
        {
            Init();

            // Grab the character’s visual root once we have a Character
            var ch = GetComponentInParent<Character>();
            if (ch != null)
            {
                _visualRoot = ch.Visuals != null ? ch.Visuals.transform : null;
                ForceHideBodySweep();   // first pass immediately
            }

        }

        void Init()
        {

            // Initialize HideBodyManager once player is ready
            /*Character character = GetComponentInParent<Character>();
            if (character != null)
            {
                HideBodyManager.Initialize(character);
            }*/

            //initial array
            Bones = new Transform[ChainLength + 1];
            fingers = new GameObject[5];
            Positions = new Vector3[ChainLength + 1];
            BonesLength = new float[ChainLength];
            StartDirectionSucc = new Vector3[ChainLength + 1];
            StartRotationBone = new Quaternion[ChainLength + 1];
            character = transform.root.GetComponent<Character>();
            //find root
            Root = transform;
            for (var i = 0; i <= ChainLength; i++)
            {
                if (Root == null)
                    throw new UnityException("The chain value is longer than the ancestor chain!");
                Root = Root.parent;
            }
            Root.localScale = new Vector3(1.1f, 1.1f, 1.1f);
            if (name == "hand_left")
                isLeftHand = true;

            //init target
            if (Target == null)
            {
                if (isLeftHand)
                {
                    Target = CameraManager.LeftHand.transform;
                    if (Pole == null) { 
                        Pole = new GameObject("LeftArmPole").transform;
                        Pole.parent = transform.parent.parent.parent.parent;
                        Pole.localPosition = new Vector3(-0.7f, -0.2f, 0f);
                    }
                    fingers[0] = transform.GetChild(6).gameObject;
                    fingers[1] = transform.GetChild(1).gameObject;
                    fingers[2] = transform.GetChild(2).gameObject;
                    fingers[3] = transform.GetChild(3).gameObject;
                    fingers[4] = transform.GetChild(4).gameObject;
                }
                else
                {
                    Target = CameraManager.RightHand.transform;
                    if (Pole == null) { 
                        Pole = new GameObject("RightArmPole").transform;
                        Pole.parent = transform.parent.parent.parent.parent;
                        Pole.localPosition = new Vector3(0.7f, -0.2f, 0f);
                    }
                    fingers[0] = transform.GetChild(5).gameObject;
                    fingers[1] = transform.GetChild(0).gameObject;
                    fingers[2] = transform.GetChild(1).gameObject;
                    fingers[3] = transform.GetChild(2).gameObject;
                    fingers[4] = transform.GetChild(3).gameObject;
                }
                DontDestroyOnLoad(Pole);
                SetPositionRootSpace(Target, GetPositionRootSpace(transform));
            }

            //init data
            var current = transform;
            CompleteLength = 0;
            for (var i = Bones.Length - 1; i >= 0; i--)
            {
                Bones[i] = current;
                StartRotationBone[i] = GetRotationRootSpace(current);

                if (i == Bones.Length - 1)
                {
                    //leaf
                    StartDirectionSucc[i] = GetPositionRootSpace(Target) - GetPositionRootSpace(current);
                }
                else
                {
                    //mid bone
                    StartDirectionSucc[i] = GetPositionRootSpace(Bones[i + 1]) - GetPositionRootSpace(current);
                    BonesLength[i] = StartDirectionSucc[i].magnitude;
                    CompleteLength += BonesLength[i];
                }
                current = current.parent;
            }
            // Increase the right arms length because the bodies standing pose usually has the body turend to the right slightly, ergo the right shoulder comes back further than the left
            // and has less reach because of it
            if (!isLeftHand)
            {
                BonesLength[0] += 0.1f;
                CompleteLength += 0.1f;
                //Bones[Bones.Length - 1].gameObject.AddComponent<SteamVR_Behaviour_Pose>();
                //SteamVR_LaserPointer laser = Bones[Bones.Length - 1].gameObject.AddComponent<SteamVR_LaserPointer>();
                //Bones[Bones.Length - 1].gameObject.AddComponent<LaserPointer>();
                //Logs.WriteWarning(laser);
                ////laser.holder.transform.Rotate(270, 0, 0);
                //laser.color = new Color(0, 0.5f, 0.6f, 0);
            }
            if (isLeftHand && character.CurrentWeapon != null && character.CurrentWeapon.TwoHanded && character.CurrentWeapon.TwoHand != Equipment.TwoHandedType.DualWield && character.CurrentWeapon.Type != Weapon.WeaponType.Bow) {
                ChangeWeapon(true);
            }

            // try to load VR Gloves bundle, spawn glove prefabs and parent to hand bones
            EnsureGloves();
            ApplyGloveVisibility();

        }

        // Core HideBody Logic
        // Do one full sweep and re-hide everything that should be hidden
        private void ForceHideBodySweep()
        {
            if (_visualRoot == null) return;

            // Disable only renderers we consider “body/armor”—never kill bones / transforms.
            var renderers = _visualRoot.GetComponentsInChildren<Renderer>(true);
            foreach (var r in renderers)
            {
                string n = r.gameObject.name.ToLowerInvariant();

                // Don’t touch weapons/slots/vfx/etc.
                if (ALWAYS_KEEP.Any(k => n.Contains(k)))
                    continue;

                // Hide body/armor pieces
                if (HIDE_TARGETS.Any(h => n.Contains(h)))
                {
                    r.enabled = false; // safer than SetActive(false)
                    continue;
                }
            }

            // Store new hash and schedule a small follow-up check (covers late-spawned visuals)
            _lastVisualsHash = ComputeVisualsHash(_visualRoot);
            _nextHideSweepAt = Time.time + 0.5f; // modest watchdog
        }

        // Fast-ish “fingerprint” of the current visuals state so we know when to re-apply
        private int ComputeVisualsHash(Transform root)
        {
            unchecked
            {
                int hash = 17;
                var renderers = root.GetComponentsInChildren<Renderer>(true);
                hash = hash * 31 + renderers.Length;

                // Incorporate renderer GO names + enabled flags + parent path depth
                for (int i = 0; i < renderers.Length; i++)
                {
                    var r = renderers[i];
                    hash = hash * 31 + (r.enabled ? 1 : 0);
                    hash = hash * 31 + r.gameObject.name.GetHashCode();

                    // light-weight path contribution
                    var p = r.transform.parent;
                    int depth = 0;
                    while (p != null && depth < 4) { hash = hash * 23 + p.name.GetHashCode(); p = p.parent; depth++; }
                }
                return hash;
            }
        }

        // Periodically and reactively ensure the body stays hidden
        private void MaintainHiddenBody()
        {
            // Visuals may not be ready yet early in scene loads
            if (_visualRoot == null)
            {
                var ch = GetComponentInParent<Character>();
                if (ch != null && ch.Visuals != null)
                {
                    _visualRoot = ch.Visuals.transform;
                    ForceHideBodySweep();
                }
                return;
            }

            // Re-run if the visuals structure changed OR a small watchdog timer fires
            int currentHash = ComputeVisualsHash(_visualRoot);
            if (currentHash != _lastVisualsHash || Time.time >= _nextHideSweepAt)
            {
                ForceHideBodySweep();
            }
        }

        public void ChangeWeapon(bool isValidTwoHandWeapon) {
            if (isLeftHand && isValidTwoHandWeapon)
            {
                Target = CameraManager.RightHand.transform;
                twoHanded = true;
                Weapon.WeaponType currentWeaponType = character.CurrentWeapon.Type;
                if (currentWeaponType == Weapon.WeaponType.Sword_2H || currentWeaponType == Weapon.WeaponType.Axe_2H || currentWeaponType == Weapon.WeaponType.Mace_2H)
                    twoHandOffset = new Vector3(-0.175f, -0.1f, -0.03f);
                else if (currentWeaponType == Weapon.WeaponType.Halberd_2H || currentWeaponType == Weapon.WeaponType.Spear_2H)
                    twoHandOffset = new Vector3(-0.35f, -0.225f, -0.07f);
            }
            else if (isLeftHand && !isValidTwoHandWeapon) { 
                Target = CameraManager.LeftHand.transform;
                twoHanded = false;
            }
        }


        void LateUpdate()
        {
            ResolveIK();

            // keep the body hidden across rebuilds
            MaintainHiddenBody();  

            // Safety: if bones were rebuilt (scene reload, sleep, etc.), re-parent gloves
            ApplyGloveVisibility();
        }

        private void ResolveIK()
        {
            if (Target == null || BonesLength.Length != ChainLength)
            {
                Init();
                //Logs.WriteWarning(name + " target is null");
            }

            Vector3 targetPosition = Target.position;
            if (isLeftHand && twoHanded)
                targetPosition += Target.forward * twoHandOffset.x + Target.transform.up * twoHandOffset.y + Target.right * twoHandOffset.z;
            if (isLeftHand) {
                TrackLeftHandFingers();
                // This offsets the VR hands so they align better with the in game hands
                targetPosition += Target.right * 0 + Target.up * 0.05f + Target.forward * -0.15f;
            }
            else { 
                TrackRightHandFingers();
                targetPosition += Target.right * 0.05f + Target.up * 0.05f + Target.forward * -0.15f;
            }

            //get position
            for (int i = 0; i < Bones.Length; i++)
                Positions[i] = GetPositionRootSpace(Bones[i]);


            targetPosition = Quaternion.Inverse(Root.rotation) * (targetPosition - Root.position);

            //1st is possible to reach?
            if ((targetPosition - GetPositionRootSpace(Bones[0])).sqrMagnitude >= CompleteLength * CompleteLength)
            {
                //just strech it
                var direction = (targetPosition - Positions[0]).normalized;
                //set everything after root
                for (int i = 1; i < Positions.Length; i++)
                    Positions[i] = Positions[i - 1] + direction * BonesLength[i - 1];
            }
            else
            {
                for (int i = 0; i < Positions.Length - 1; i++)
                    Positions[i + 1] = Vector3.Lerp(Positions[i + 1], Positions[i] + StartDirectionSucc[i], SnapBackStrength);

                for (int iteration = 0; iteration < Iterations; iteration++)
                {
                    //back
                    for (int i = Positions.Length - 1; i > 0; i--)
                    {
                        if (i == Positions.Length - 1)
                            Positions[i] = targetPosition; //set it to target
                        else
                            Positions[i] = Positions[i + 1] + (Positions[i] - Positions[i + 1]).normalized * BonesLength[i]; //set in line on distance
                    }

                    //forward
                    for (int i = 1; i < Positions.Length; i++)
                        Positions[i] = Positions[i - 1] + (Positions[i] - Positions[i - 1]).normalized * BonesLength[i - 1];

                    //close enough?
                    if ((Positions[Positions.Length - 1] - targetPosition).sqrMagnitude < Delta * Delta)
                        break;
                }
            }

            //move towards pole
            if (Pole != null)
            {
                var polePosition = GetPositionRootSpace(Pole);
                for (int i = 1; i < Positions.Length - 1; i++)
                {
                    var plane = new Plane(Positions[i + 1] - Positions[i - 1], Positions[i - 1]);
                    var projectedPole = plane.ClosestPointOnPlane(polePosition);
                    var projectedBone = plane.ClosestPointOnPlane(Positions[i]);
                    var angle = Vector3.SignedAngle(projectedBone - Positions[i - 1], projectedPole - Positions[i - 1], plane.normal);
                    Positions[i] = Quaternion.AngleAxis(angle, plane.normal) * (Positions[i] - Positions[i - 1]) + Positions[i - 1];
                }
            }

            //set position & rotation
            for (int i = 0; i < Positions.Length; i++)
            {
                if (i == Positions.Length - 1)
                {
                    Bones[i].rotation = Target.transform.rotation;
                    if (isLeftHand)
                        Bones[i].Rotate(-34, 15, -217);
                    else
                        Bones[i].Rotate(-34, 15, -200);
                }
                else
                    SetRotationRootSpace(Bones[i], Quaternion.FromToRotation(StartDirectionSucc[i], Positions[i + 1] - Positions[i]) * Quaternion.Inverse(StartRotationBone[i]));
                SetPositionRootSpace(Bones[i], Positions[i]);
            }
        }

        private Vector3 GetPositionRootSpace(Transform current)
        {
            if (Root == null)
                return current.position;
            else
                return Quaternion.Inverse(Root.rotation) * (current.position - Root.position);
        }

        private void SetPositionRootSpace(Transform current, Vector3 position)
        {
            if (Root == null)
                current.position = position;
            else
                current.position = Root.rotation * position + Root.position;
        }

        private Quaternion GetRotationRootSpace(Transform current)
        {
            //inverse(after) * before => rot: before -> after
            if (Root == null)
                return current.rotation;
            else
                return Quaternion.Inverse(current.rotation) * Root.rotation;
        }

        private void SetRotationRootSpace(Transform current, Quaternion rotation)
        {
            if (Root == null)
                current.rotation = rotation;
            else
                current.rotation = Root.rotation * rotation;
        }


        private void TrackLeftHandFingers()
        {
            // Set thumb position
            fingers[0].transform.localRotation = Quaternion.identity;
            fingers[0].transform.Rotate(10, 90 - 80 * SteamVR_Actions._default.SkeletonLeftHand.fingerCurls[0], 40);
            fingers[0].transform.GetChild(0).GetChild(0).localRotation = Quaternion.identity;
            fingers[0].transform.GetChild(0).GetChild(0).Rotate(360 - 70 * SteamVR_Actions._default.SkeletonLeftHand.fingerCurls[0], 360 - 30 * SteamVR_Actions._default.SkeletonLeftHand.fingerCurls[0], 0);
            for (int i = 1; i < 5; i++)
            {
                // X bends fingers backwards and forwards
                // Y twists them around
                // X is left and right

                fingers[i].transform.localRotation = Quaternion.identity;
                // Set the 4 fingers rotation to straight, then bend based on finger curl input
                fingers[i].transform.Rotate(200 + 50 * SteamVR_Actions._default.SkeletonLeftHand.fingerCurls[i], 250 - 10 * SteamVR_Actions._default.SkeletonLeftHand.fingerCurls[i], 180 + 10 * SteamVR_Actions._default.SkeletonLeftHand.fingerCurls[i]);

                fingers[i].transform.GetChild(0).localRotation = Quaternion.identity;
                // Pointer and middle finger have an extra joint so 
                if (i == 1 || i == 2)
                {
                    fingers[i].transform.GetChild(0).Rotate(350 - 55 * SteamVR_Actions._default.SkeletonLeftHand.fingerCurls[i], 0, 0);
                    fingers[i].transform.GetChild(0).GetChild(0).localRotation = Quaternion.identity;
                    fingers[i].transform.GetChild(0).GetChild(0).Rotate(350 - 55 * SteamVR_Actions._default.SkeletonLeftHand.fingerCurls[i], 0, 0);
                }
                else
                    fingers[i].transform.GetChild(0).Rotate(350 - 70 * SteamVR_Actions._default.SkeletonLeftHand.fingerCurls[i], 0, 0);
            }
        }
        private void TrackRightHandFingers()
        {
            fingers[0].transform.localRotation = Quaternion.identity;
            fingers[0].transform.Rotate(350, 300 + 50 * SteamVR_Actions._default.SkeletonRightHand.fingerCurls[0], 320);
            fingers[0].transform.GetChild(0).GetChild(0).localRotation = Quaternion.identity;
            fingers[0].transform.GetChild(0).GetChild(0).Rotate(340 - 20 * SteamVR_Actions._default.SkeletonRightHand.fingerCurls[0], 20, 0 + 70 * SteamVR_Actions._default.SkeletonRightHand.fingerCurls[0]);

            for (int i = 1; i < 5; i++)
            {
                fingers[i].transform.localRotation = Quaternion.identity;
                fingers[i].transform.Rotate(350 - 50 * SteamVR_Actions._default.SkeletonRightHand.fingerCurls[i], 275 + 10 * SteamVR_Actions._default.SkeletonRightHand.fingerCurls[i], 0);
                fingers[i].transform.GetChild(0).localRotation = Quaternion.identity;

                if (i == 1 || i == 2)
                {
                    fingers[i].transform.GetChild(0).Rotate(350 - 50 * SteamVR_Actions._default.SkeletonRightHand.fingerCurls[i], 0, 0);
                    fingers[i].transform.GetChild(0).GetChild(0).localRotation = Quaternion.identity;
                    fingers[i].transform.GetChild(0).GetChild(0).Rotate(350 - 50 * SteamVR_Actions._default.SkeletonRightHand.fingerCurls[i], 0, 0);

                }
                else
                    fingers[i].transform.GetChild(0).Rotate(350 - 80 * SteamVR_Actions._default.SkeletonRightHand.fingerCurls[i], 0, 0);
            }
        }



        //VR GLOVES HELPER METHODS
        private void EnsureGloves()
        {
            // We only ever spawn ONE glove per ArmIK instance (left ArmIK spawns left glove, right spawns right glove)
            if (isLeftHand)
            {
                if (_gloveL != null) return;
            }
            else
            {
                if (_gloveR != null) return;
            }

            // Load prefabs once from bundle
            if (!_gloveBundleTried && (_glovePrefabL == null || _glovePrefabR == null))
            {
                _gloveBundleTried = true;
                try
                {
                    string path = Path.Combine(BepInEx.Paths.PluginPath, "vrgloves.bundle");
                    var bundle = AssetBundle.LoadFromFile(path);
                    if (bundle == null)
                    {
                        //Debug.Log("[ArmIK] vrgloves.bundle not found at: " + path);
                    }
                    else
                    {
                        _glovePrefabL = bundle.LoadAsset<GameObject>("LeftGlove");
                        _glovePrefabR = bundle.LoadAsset<GameObject>("RightGlove");

                       // if (_glovePrefabL == null) Debug.Log("[ArmIK] LeftGlove prefab not found in bundle.");
                       // if (_glovePrefabR == null) Debug.Log("[ArmIK] RightGlove prefab not found in bundle.");
                    }
                }
                catch (System.Exception e)
                {
                   // Debug.Log("[ArmIK] Exception loading vrgloves.bundle: " + e);
                }
            }

            // Parent to the IK-driven in-game hand (NOT the controller target)
            // At this point Init() has run and 'transform' is the in-game hand bone.
            Transform handBone = transform;

            if (isLeftHand)
            {
                if (_glovePrefabL == null || handBone == null) return;

                _gloveL = Instantiate(_glovePrefabL, handBone, false);
                _gloveL.name = "VRGlove_Left";
                _gloveL.transform.localPosition = GLOVE_L_POS;
                _gloveL.transform.localRotation = Quaternion.Euler(GLOVE_L_ROT);
                _gloveL.transform.localScale = GLOVE_SCALE;
                _gloveL.SetActive(true);

              //  Debug.Log("[ArmIK] Spawned LeftGlove under hand_left bone.");
            }
            else
            {
                if (_glovePrefabR == null || handBone == null) return;

                _gloveR = Instantiate(_glovePrefabR, handBone, false);
                _gloveR.name = "VRGlove_Right";
                _gloveR.transform.localPosition = GLOVE_R_POS;
                _gloveR.transform.localRotation = Quaternion.Euler(GLOVE_R_ROT);
                _gloveR.transform.localScale = GLOVE_SCALE;
                _gloveR.SetActive(true);

              //  Debug.Log("[ArmIK] Spawned RightGlove under hand_right bone.");
            }
        }

        // No longer hide gloves based on weapons — we want them always visible.
        // Keep this function stubbed so your existing calls don't break builds.
        private void ApplyGloveVisibility()
        {
            if (_gloveL) _gloveL.SetActive(true);
            if (_gloveR) _gloveR.SetActive(true);
        }






    }
}