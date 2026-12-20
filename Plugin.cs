using BepInEx;
using System;
using HarmonyLib;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Unity.XR.OpenVR;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR.Management;
using Valve.VR;

namespace OutwardVR;

[BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
public class Plugin : BaseUnityPlugin
{
    public static string gameExePath = Process.GetCurrentProcess().MainModule.FileName;
    public static string gamePath = Path.GetDirectoryName(gameExePath);
    public static string HMDModel = "";

    public static XRManagerSettings managerSettings = null;
    public static List<UnityEngine.XR.XRDisplaySubsystemDescriptor> displaysDescs =
        new List<UnityEngine.XR.XRDisplaySubsystemDescriptor>();
    public static List<UnityEngine.XR.XRDisplaySubsystem> displays =
        new List<UnityEngine.XR.XRDisplaySubsystem>();
    public static UnityEngine.XR.XRDisplaySubsystem MyDisplay = null;

    public static GameObject SecondEye = null;
    public static Camera SecondCam = null;

    private bool vrStarted = false;

    private void Awake()
    {
        Logger.LogInfo($"Plugin {MyPluginInfo.PLUGIN_GUID} is loaded!");
        Logger.LogInfo("[LATE-ALL v6] Flat startup; VR + Harmony wait for main menu.");

        PlayerPrefs.SetInt("XBOX_EN", 1);

        /*
         * Do not touch Harmony, SteamVR, OpenVR or XR here.
         *
         * The newest Outward build must finish its normal startup/display/
         * resolution work before anything VR-related starts.
         */
        StartCoroutine(WaitForMainMenuThenStartVR());
    }

    private IEnumerator WaitForMainMenuThenStartVR()
    {
        MainScreen mainScreen = null;

        Logger.LogInfo("[LATE-ALL v6] Waiting for MainScreen...");

        while (mainScreen == null)
        {
            mainScreen = FindObjectOfType<MainScreen>();
            yield return null;
        }

        Logger.LogInfo(
            "[LATE-ALL v6] MainScreen detected. Waiting 1 second for flat menu startup to settle..."
        );

        yield return new WaitForSecondsRealtime(1.0f);

        if (vrStarted)
            yield break;

        vrStarted = true;

        Logger.LogInfo("[LATE-ALL v6] Starting complete VR stack now.");

        InitializeVR();

        /*
         * IMPORTANT:
         * SteamVR.Initialize() returns before OpenVR has necessarily finished
         * enumerating the two motion controllers. In the previous build we
         * initialized the Rewired/menu controller immediately, and the log showed
         * both Quest controllers connecting only AFTER that setup.
         *
         * Wait until both OpenVR controller devices actually exist, then refresh
         * SteamVR Input so boolean button bindings and source handles are built
         * against the live controllers.
         */
        Logger.LogInfo("[LATE-ALL v6] Waiting for both OpenVR controllers...");

        float controllerWaitDeadline = Time.realtimeSinceStartup + 5.0f;

        while (!AreBothOpenVRControllersConnected() &&
               Time.realtimeSinceStartup < controllerWaitDeadline)
        {
            yield return null;
        }

        Logger.LogInfo(
            "[LATE-ALL v6] Controller wait complete. Connected controllers: " +
            CountConnectedOpenVRControllers()
        );

        SteamVR_Input.Initialize(true);

        // Explicitly reactivate the generated default action set after the forced
        // input refresh. This is the set containing LeftJoystick and A/B/X/Y.
        SteamVR_Actions._default.Activate();

        // Give SteamVR_Behaviour a couple of Update cycles to populate the newly
        // refreshed action data before Rewired begins consuming it.
        yield return null;
        yield return null;

        Logger.LogInfo(
            "[LATE-ALL v6] SteamVR bindings after controller connect: " +
            "LeftJoystick=" + SteamVR_Actions._default.LeftJoystick.activeBinding +
            ", A=" + SteamVR_Actions._default.ButtonA.activeBinding +
            ", B=" + SteamVR_Actions._default.ButtonB.activeBinding +
            ", X=" + SteamVR_Actions._default.ButtonX.activeBinding +
            ", Y=" + SteamVR_Actions._default.ButtonY.activeBinding
        );

        /*
         * The original mod hardcodes Outward's Rewired action IDs. Resolve the
         * main-menu confirm action by NAME against the currently running game so
         * this survives any action-ID reorder in newer Outward builds.
         */
        int oldQuickActionId = RewiredAddons.QuickActionID;
        int runtimeQuickActionId =
            Rewired.ReInput.mapping.GetActionId("QuickAction");

        if (runtimeQuickActionId >= 0)
        {
            RewiredAddons.QuickActionID = runtimeQuickActionId;

            Logger.LogInfo(
                "[LATE-ALL v6] Rewired QuickAction: old hardcoded ID=" +
                oldQuickActionId +
                ", runtime ID=" +
                runtimeQuickActionId
            );
        }
        else
        {
            Logger.LogWarning(
                "[LATE-ALL v6] Rewired action named QuickAction was not found; " +
                "keeping hardcoded ID " + oldQuickActionId
            );
        }

        /*
         * Install all normal OutwardVR patches only after SteamVR input and the
         * physical controllers are ready.
         */
        Harmony.CreateAndPatchAll(Assembly.GetExecutingAssembly());

        /*
         * LATE-HARMONY STATE RESTORE:
         *
         * MiscPatches normally captures this in its CharacterUI.Awake postfix:
         *
         *     characterUIInstance = __instance;
         *
         * But CharacterUI.Awake already ran before we installed Harmony, so the
         * field is otherwise null. CameraHandler.UpdateMovement dereferences this
         * every frame to check IsMenuFocused / IsDialogueInProgress, which causes
         * the gameplay NullReferenceException and kills stick movement.
         */
        if (mainScreen != null && mainScreen.CharacterUI != null)
        {
            MiscPatches.characterUIInstance = mainScreen.CharacterUI;

            Logger.LogInfo(
                "[STATE-RESTORE] Restored MiscPatches.characterUIInstance from MainScreen.CharacterUI."
            );
        }
        else
        {
            Logger.LogWarning(
                "[STATE-RESTORE] MainScreen.CharacterUI was null; gameplay movement may still fail."
            );
        }

        /*
         * MainScreen.FirstUpdate already happened while the game was still flat,
         * so the original MenuPatches.SetMainMenuPlacement postfix was missed.
         *
         * That method is CRITICAL: it creates/initializes the Rewired VR
         * controller, converts the menu canvas to world space, reparents Camera.main
         * to tempCamHolder, and adds SteamVR_TrackedObject to the main-menu camera.
         *
         * Recover the randomized title-screen ID, then replay the missed method.
         */
        RestoreCurrentTitleScreenSelection();
        ReplayMissedMainMenuSetup(mainScreen);

        /*
         * Gameplay camera setup will occur normally when the user loads a save,
         * because the full Harmony patch set now exists before that level load.
         * This also gives the camera patch an immediate chance if appropriate.
         */
        OutwardVR.camera.CameraHandler.cameraFixed = false;

        Logger.LogInfo(
            "[LATE-ALL v6] VR + Harmony + main-menu VR setup complete."
        );

        /*
         * The newest Outward build is receiving the VR joystick through Rewired,
         * but its title-screen confirm path is not reacting to QuickAction even
         * though SteamVR ButtonA itself is valid.
         *
         * Bridge A/B directly into Unity's EventSystem ONLY while this MainScreen
         * exists. The joystick still controls selection normally; A simply submits
         * the currently selected UI object and B sends Cancel.
         *
         * Once a game is loaded and this MainScreen is destroyed, this coroutine
         * exits and gameplay controls remain entirely on the normal OutwardVR path.
         */
        StartCoroutine(BridgeTitleMenuButtons(mainScreen));
    }

    private IEnumerator BridgeTitleMenuButtons(MainScreen mainScreen)
    {
        Logger.LogInfo(
            "[MENU-BRIDGE] A=Submit and B=Cancel bridge active for title menu."
        );

        while (mainScreen != null)
        {
            /*
             * MainScreen persists longer than expected in this Outward build.
             * Disable this title-only bridge as soon as a real level load starts
             * so it can never consume gameplay A/B presses.
             */
            if (NetworkLevelLoader.Instance != null &&
                !NetworkLevelLoader.Instance.IsOverallLoadingDone)
            {
                Logger.LogInfo(
                    "[MENU-BRIDGE] Level loading started; title-menu bridge disabled."
                );
                yield break;
            }

            EventSystem eventSystem = EventSystem.current;

            if (eventSystem != null)
            {
                if (SteamVR_Actions._default.ButtonA.stateDown)
                {
                    GameObject selected = eventSystem.currentSelectedGameObject;

                    if (selected != null)
                    {
                        Logger.LogInfo(
                            "[MENU-BRIDGE] Submit -> " + selected.name
                        );

                        BaseEventData eventData = new BaseEventData(eventSystem);

                        ExecuteEvents.Execute<ISubmitHandler>(
                            selected,
                            eventData,
                            ExecuteEvents.submitHandler
                        );
                    }
                    else
                    {
                        Logger.LogWarning(
                            "[MENU-BRIDGE] A pressed but EventSystem has no selected GameObject."
                        );
                    }
                }

                if (SteamVR_Actions._default.ButtonB.stateDown)
                {
                    GameObject selected = eventSystem.currentSelectedGameObject;

                    if (selected != null)
                    {
                        Logger.LogInfo(
                            "[MENU-BRIDGE] Cancel -> " + selected.name
                        );

                        BaseEventData eventData = new BaseEventData(eventSystem);

                        ExecuteEvents.Execute<ICancelHandler>(
                            selected,
                            eventData,
                            ExecuteEvents.cancelHandler
                        );
                    }
                }
            }

            yield return null;
        }

        Logger.LogInfo(
            "[MENU-BRIDGE] MainScreen destroyed; title-menu bridge disabled."
        );
    }

    private void InitializeVR()
    {
        SteamVR_Actions.PreInitialize();

        SteamVR_Settings.instance.pauseGameWhenDashboardVisible = true;

        var generalSettings =
            ScriptableObject.CreateInstance<XRGeneralSettings>();

        managerSettings =
            ScriptableObject.CreateInstance<XRManagerSettings>();

        var xrLoader =
            ScriptableObject.CreateInstance<OpenVRLoader>();

        var settings = OpenVRSettings.GetSettings();
        settings.StereoRenderingMode =
            OpenVRSettings.StereoRenderingModes.MultiPass;

        generalSettings.Manager = managerSettings;

        managerSettings.loaders.Clear();
        managerSettings.loaders.Add(xrLoader);

        /*
         * Keep the original known-working Cybensis XR sequence intact.
         * The compatibility change is only WHEN this runs.
         */
        managerSettings.InitializeLoaderSync();

        XRGeneralSettings.AttemptInitializeXRSDKOnLoad();
        XRGeneralSettings.AttemptStartXRSDKOnBeforeSplashScreen();

        SteamVR.Initialize();

        Logger.LogInfo(
            "[LATE-ALL v6] SteamVR state: " + SteamVR.initializedState
        );

        SteamVR_Actions._default.RightHandPose.AddOnUpdateListener(
            SteamVR_Input_Sources.RightHand,
            UpdateRightHand
        );

        SteamVR_Actions._default.LeftHandPose.AddOnUpdateListener(
            SteamVR_Input_Sources.Any,
            UpdateLeftHand
        );
    }

    private void RestoreCurrentTitleScreenSelection()
    {
        try
        {
            string chosen = null;

            GameObject[] allObjects = FindObjectsOfType<GameObject>();

            const string prefix = "StartScreen_DEFED_";

            foreach (GameObject go in allObjects)
            {
                if (go == null || string.IsNullOrEmpty(go.name))
                    continue;

                if (!go.name.StartsWith(prefix))
                    continue;

                string remainder = go.name.Substring(prefix.Length);

                if (!string.IsNullOrEmpty(remainder))
                {
                    /*
                     * Names look like:
                     * StartScreen_DEFED_E(Clone)
                     * StartScreen_DEFED_A(Clone)
                     * StartScreen_DEFED_0(Clone)
                     */
                    chosen = remainder.Substring(0, 1);
                    break;
                }
            }

            if (chosen == null)
            {
                Logger.LogWarning(
                    "[LATE-ALL v6] Could not detect StartScreen_DEFED_* object. " +
                    "Menu tracking will still be initialized, but initial menu position may be wrong."
                );
                return;
            }

            Type menuPatchesType = typeof(OutwardVR.UI.MenuPatches);

            FieldInfo chosenTitleScreenField =
                menuPatchesType.GetField(
                    "chosenTitleScreen",
                    BindingFlags.NonPublic |
                    BindingFlags.Static
                );

            if (chosenTitleScreenField == null)
            {
                Logger.LogWarning(
                    "[LATE-ALL v6] Could not find MenuPatches.chosenTitleScreen."
                );
                return;
            }

            chosenTitleScreenField.SetValue(null, chosen);

            Logger.LogInfo(
                "[LATE-ALL v6] Restored title screen selection: " + chosen
            );
        }
        catch (System.Exception e)
        {
            Logger.LogError(
                "[LATE-ALL v6] Failed restoring title screen selection: " + e
            );
        }
    }

    private void ReplayMissedMainMenuSetup(MainScreen mainScreen)
    {
        try
        {
            if (mainScreen == null)
            {
                Logger.LogError(
                    "[LATE-ALL v6] Cannot replay main-menu setup: MainScreen is null."
                );
                return;
            }

            Type menuPatchesType = typeof(OutwardVR.UI.MenuPatches);

            MethodInfo setMainMenuPlacement =
                menuPatchesType.GetMethod(
                    "SetMainMenuPlacement",
                    BindingFlags.NonPublic |
                    BindingFlags.Static
                );

            if (setMainMenuPlacement == null)
            {
                Logger.LogError(
                    "[LATE-ALL v6] Could not find MenuPatches.SetMainMenuPlacement."
                );
                return;
            }

            Logger.LogInfo(
                "[LATE-ALL v6] Replaying missed MainScreen VR setup..."
            );

            setMainMenuPlacement.Invoke(
                null,
                new object[] { mainScreen }
            );

            Logger.LogInfo(
                "[LATE-ALL v6] Main-menu VR setup replayed successfully."
            );
        }
        catch (System.Exception e)
        {
            Logger.LogError(
                "[LATE-ALL v6] Main-menu VR setup replay failed: " + e
            );
        }
    }

    private static int CountConnectedOpenVRControllers()
    {
        CVRSystem system = OpenVR.System;

        if (system == null)
            return 0;

        int count = 0;

        for (uint i = 0; i < OpenVR.k_unMaxTrackedDeviceCount; i++)
        {
            if (!system.IsTrackedDeviceConnected(i))
                continue;

            if (system.GetTrackedDeviceClass(i) ==
                ETrackedDeviceClass.Controller)
            {
                count++;
            }
        }

        return count;
    }

    private static bool AreBothOpenVRControllersConnected()
    {
        return CountConnectedOpenVRControllers() >= 2;
    }

    private static void UpdateRightHand(
        SteamVR_Action_Pose fromAction,
        SteamVR_Input_Sources fromSource)
    {
        if (CameraManager.RightHand)
        {
            CameraManager.RightHand.transform.localPosition =
                fromAction.localPosition;

            CameraManager.RightHand.transform.localRotation =
                fromAction.localRotation;
        }
    }

    private static void UpdateLeftHand(
        SteamVR_Action_Pose fromAction,
        SteamVR_Input_Sources fromSource)
    {
        if (CameraManager.LeftHand)
        {
            CameraManager.LeftHand.transform.localPosition =
                fromAction.localPosition;

            CameraManager.LeftHand.transform.localRotation =
                fromAction.localRotation;
        }
    }

    private static void InitSteamVR()
    {
        SteamVR_Actions.PreInitialize();
        SteamVR.Initialize();
        SteamVR_Settings.instance.pauseGameWhenDashboardVisible = true;
        SteamVR_Settings.instance.trackingSpace =
            ETrackingUniverseOrigin.TrackingUniverseSeated;
        SteamVR_Settings.instance.pauseGameWhenDashboardVisible = false;
        SteamVR_Settings.instance.lockPhysicsUpdateRateToRenderFrequency = false;
    }
}
