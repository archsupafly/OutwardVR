using UnityEngine;
using Valve.VR;
using Valve.VR.Extras;

namespace OutwardVR;

public static class CameraManager
{
    public static SteamVR_LaserPointer laserPointer;

    static CameraManager()
    {
        PoseDiag("CameraManager TYPE LOADED - POSE DRIVER BUILD");
    }

    private static void PoseDiag(string msg)
    {
        //Debug.LogWarning("[OutwardVR PoseDiag] " + msg);
      //  Logs.WriteWarning("[OutwardVR PoseDiag] " + msg);
    }

    public static void Setup()
    {
        PoseDiag("Setup ENTER");

        if (VROrigin == null)
        {
            PoseDiag("Creating VROrigin");
            VROrigin = new GameObject();
            VROrigin.transform.Rotate(0f, 270f, 0f, Space.Self);
        }

        //VROrigin.transform.parent = Camera.main.transform.parent.parent;
        PoseDiag("Before SpawnHands RightHandNull=" + (RightHand == null) + " LeftHandNull=" + (LeftHand == null));
        SpawnHands();
        PoseDiag("After SpawnHands RightHandNull=" + (RightHand == null) + " LeftHandNull=" + (LeftHand == null));

        if (Camera.main != null)
        {
            PoseDiag("Camera.main exists. Parenting hands to " + (Camera.main.transform.parent != null ? Camera.main.transform.parent.name : "null"));

            if (RightHand)
                RightHand.transform.parent = Camera.main.transform.parent;
            if (LeftHand)
                LeftHand.transform.parent = Camera.main.transform.parent;
        }
        else
        {
            PoseDiag("Camera.main is NULL in Setup");
        }
    }

    public class ExplicitSteamVRPoseDriver : MonoBehaviour
    {
        public SteamVR_Action_Pose poseAction;
        public SteamVR_Input_Sources inputSource;

        private int frameCount = 0;
        private Vector3 lastPosition;
        private bool loggedStartup = false;

        private void Start()
        {
            PoseDiag(
                "ExplicitSteamVRPoseDriver START " + gameObject.name +
                " inputSource=" + inputSource +
                " poseActionNull=" + (poseAction == null)
            );

            if (poseAction != null)
            {
                PoseDiag(
                    "ExplicitSteamVRPoseDriver ACTION " + gameObject.name +
                    " fullPath=" + poseAction.fullPath +
                    " active=" + poseAction.active +
                    " activeBinding=" + poseAction.activeBinding
                );
            }

            var badPoseComponents = GetComponents<SteamVR_Behaviour_Pose>();
            PoseDiag(
                gameObject.name +
                " SteamVR_Behaviour_Pose count=" + badPoseComponents.Length
            );
        }

        private void Update()
        {
            frameCount++;

            if (poseAction == null)
            {
                if (frameCount % 300 == 0)
                    PoseDiag(gameObject.name + " poseAction is NULL");
                return;
            }

            bool active = poseAction.GetActive(inputSource);
            bool activeBinding = poseAction.GetActiveBinding(inputSource);

            Vector3 pos = poseAction.GetLocalPosition(inputSource);
            Quaternion rot = poseAction.GetLocalRotation(inputSource);

            transform.localPosition = pos;
            transform.localRotation = rot;

            if (!loggedStartup || frameCount % 300 == 0)
            {
                loggedStartup = true;

                float moved = Vector3.Distance(lastPosition, pos);
                lastPosition = pos;

                PoseDiag(
                    "ExplicitSteamVRPoseDriver UPDATE " + gameObject.name +
                    " inputSource=" + inputSource +
                    " fullPath=" + poseAction.fullPath +
                    " active=" + active +
                    " activeBinding=" + activeBinding +
                    " pos=" + pos +
                    " rotEuler=" + rot.eulerAngles +
                    " movedSinceLastLog=" + moved +
                    " parent=" + (transform.parent != null ? transform.parent.name : "null")
                );
            }
        }
    }

    public static void SpawnHands()
    {
        PoseDiag("SpawnHands ENTER RightHandNull=" + (RightHand == null) + " LeftHandNull=" + (LeftHand == null));

        if (!RightHand)
        {
            //RightHand = GameObject.Instantiate(AssetLoader.RightHandBase, Vector3.zero, Quaternion.identity);
            RightHand = new GameObject("RightHand");

            var rightPose = RightHand.AddComponent<ExplicitSteamVRPoseDriver>();
            rightPose.poseAction = SteamVR_Actions._default.RightHandPose;
            rightPose.inputSource = SteamVR_Input_Sources.RightHand;

            //RightHand.AddComponent<SteamVR_Skeleton_Poser>();
            RightHand.transform.parent = VROrigin.transform;
            PoseDiag("Created RightHand with ExplicitSteamVRPoseDriver poseActionNull=" + (rightPose.poseAction == null));
        }
        else
        {
            PoseDiag("RightHand already exists. Component count ExplicitSteamVRPoseDriver=" + RightHand.GetComponents<ExplicitSteamVRPoseDriver>().Length + " SteamVR_Behaviour_Pose=" + RightHand.GetComponents<SteamVR_Behaviour_Pose>().Length);
        }

        if (!LeftHand)
        {
            //LeftHand = GameObject.Instantiate(AssetLoader.LeftHandBase, Vector3.zero, Quaternion.identity);
            LeftHand = new GameObject("LeftHand");

            var leftPose = LeftHand.AddComponent<ExplicitSteamVRPoseDriver>();
            leftPose.poseAction = SteamVR_Actions._default.LeftHandPose;
            leftPose.inputSource = SteamVR_Input_Sources.LeftHand;

            LeftHand.transform.parent = VROrigin.transform;
            PoseDiag("Created LeftHand with ExplicitSteamVRPoseDriver poseActionNull=" + (leftPose.poseAction == null));
        }
        else
        {
            PoseDiag("LeftHand already exists. Component count ExplicitSteamVRPoseDriver=" + LeftHand.GetComponents<ExplicitSteamVRPoseDriver>().Length + " SteamVR_Behaviour_Pose=" + LeftHand.GetComponents<SteamVR_Behaviour_Pose>().Length);
        }
    }




    public enum VRCameraMode
    {
        DemeoLike,
        FirstPerson,
        Cutscene,
        UI
    }


    // VR Origin and body stuff
    public static Transform OriginalCameraParent = null;
    public static GameObject VROrigin = new GameObject();
    public static GameObject LeftHand = null;
    public static GameObject RightHand = null;


}
