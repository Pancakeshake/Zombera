#region

using System;
using System.Collections.Generic;
using System.IO;
#if UNITY_EDITOR
using UnityEditor;
#endif
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Zombera.Core;
using Zombera.Systems;
using Zombera.UI.SettingsV2;
using EventSystem = UnityEngine.EventSystems.EventSystem;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

#endregion

// ReSharper disable LoopCanBeConvertedToQuery

namespace Zombera.UI.Menus
{
    /// <summary>
    ///     Controls top-level main menu actions and routes into menu subpanels.
    /// </summary>
    public sealed partial class MainMenuController : MonoBehaviour
    {
        [Header("Root")] [SerializeField] private GameObject menuRoot;

        [Header("Buttons")] [SerializeField] private Button continueButton;
        [SerializeField] private Button startGameButton;
        [SerializeField] private Button loadGameButton;
        [SerializeField] private Button settingsButton;
        [SerializeField] private Button quitButton;

        [Header("Panels")] [SerializeField] private CharacterCreatorController characterCreatorPanel;

        [SerializeField] private SettingsPageController settingsPanel;
        [SerializeField] private SaveGameMenuController loadSavePanel;

        [Header("Visuals")] [SerializeField] private Graphic mainTitleImage;

        [Header("Audio")]
        [SerializeField]
        private AudioClip menuClickSfx;

        [SerializeField] private string menuClickSfxAssetPath = "Assets/03_ThirdParty/Universal Sound FX/BUTTONS/BUTTON_Click_Electric_Sander_Crop_02_mono.wav";

        [SerializeField] [Range(0f, 1f)] private float menuClickVolume = 1f;

        [Header("Load")] [SerializeField] private string loadGameSlotId = string.Empty;

        [SerializeField] private bool disableLoadButtonWhenSaveMissing = true;
        [SerializeField] private string loadGameSaveFolderName = "Saves";

        [Header("Flow")] [SerializeField] private bool requireCharacterCreationBeforeStart = true;

        [SerializeField] private bool loadCharacterCreatorOnStartRequest = true;
        [SerializeField] private bool allowCharacterCreatorBypassWhenUiBlocked;
        [SerializeField] [Min(0.1f)] private float repeatedStartBypassWindowSeconds = 1.5f;

        [Header("Input Fallback")] [SerializeField]
        private bool enablePointerFallbackWhenUiEventsFail = true;

        [Header("Scene")] [SerializeField] private string worldSceneName = "World";

        [SerializeField] private bool useLoadingSceneWhenNoGameManager = true;
        [SerializeField] private string loadingSceneName = "Loading";

        [Header("New Game World")]
        [SerializeField] private WorldMapSizeTier selectedMapSizeTier = WorldMapSizeTierDefaults.Default;

        [SerializeField] private int worldSeed = WorldSeedDefaults.Pinned;
        [SerializeField] private Dropdown mapSizeTierDropdown;
        [SerializeField] private InputField worldSeedInputField;

        private readonly Dictionary<Button, UnityAction> _boundClickHandlers = new();
        private AudioSource _uiClickAudioSource;

        public bool IsInitialized { get; private set; }

        private void Awake()
        {
            Initialize();
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (menuClickSfx == null && !string.IsNullOrWhiteSpace(menuClickSfxAssetPath))
                menuClickSfx = AssetDatabase.LoadAssetAtPath<AudioClip>(menuClickSfxAssetPath);
        }
#endif

        private void Start()
        {
            EnsureDisplayCameraPresent();
            EnsureButtonsBound();
            RefreshLoadGameButtonState();
            RuntimeUiEventSystemUtility.EnsureInteractiveEventSystem();

            // Defensive cleanup in case a previous load flow left the persistent overlay alive.
            LoadingScreenOverlay.Hide();
            DismissBootSplash();
        }

        private const string BootSplashCanvasName = "BootSplashCanvas";

        /// <summary>
        ///     Removes the boot splash screen if it is still standing.
        /// </summary>
        /// <remarks>
        ///     IT IS AN ORPHAN, AND THAT IS THE WHOLE BUG. The canvas is a two-object hierarchy - a Canvas and one
        ///     opaque <c>Background</c> image at rgb 0.02 - marked <c>DontDestroyOnLoad</c>, and NOTHING IN THE PROJECT
        ///     REFERS TO IT: searching every script for "Splash" returns no matches at all, so no load flow ever takes
        ///     it down. It therefore survives into the main menu and, at sorting order -100, covers the world behind
        ///     the UI.
        ///     <para>
        ///         THAT IS WHY IT DOES NOT READ AS AN OVERLAY. It draws in front of the scene and behind the menu, so
        ///         there is no edge to see against the interface - the menu simply looks dark, and the character
        ///         preview beside it, which is its own render texture drawn on top, looks correctly lit. The one visible
        ///         clue is the margin: its rect is 1904x1071 rather than the screen's 1920x1080.
        ///     </para>
        /// </remarks>
        private static void DismissBootSplash()
        {
            foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (canvas == null || canvas.name != BootSplashCanvasName) continue;

                Destroy(canvas.gameObject);
            }
        }

        private void EnsureDisplayCameraPresent()
        {
            var activeScene = gameObject.scene;
            var cameras = FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None);

            // A DISPLAY CAMERA THAT ALREADY EXISTS IS USED, NOT COMPETED WITH. The search below is scoped to this
            // scene, which is correct for finding a preview camera to copy framing from - but it also meant the
            // persistent display camera on the GameManager was invisible here, so the menu built a second one on
            // every entry and the two swapped ownership of the screen. Checking for a usable display camera first
            // makes this fallback what its name says: a fallback.
            var existingDisplayCamera = DisplayCameraUtility.FindDisplayCamera();
            if (existingDisplayCamera != null)
            {
                if (Application.isEditor || Debug.isDebugBuild)
                    Debug.Log("[MainMenuController] Reusing existing display camera '" + existingDisplayCamera.name +
                              "' (no fallback created).", this);

                return;
            }

            Camera previewReference = null;

            foreach (var cam in cameras)
            {
                if (cam == null || cam.gameObject.scene != activeScene || !cam.gameObject.activeInHierarchy || !cam.enabled)
                    continue;

                if (cam.targetTexture == null && cam.targetDisplay == 0 && cam.cameraType == CameraType.Game)
                    return;

                if (previewReference == null && cam.cameraType == CameraType.Game)
                    previewReference = cam;
            }

            var cameraObject = new GameObject("MainMenuDisplayCamera") { tag = "MainCamera" };
            cameraObject.transform.SetParent(transform, false);

            var displayCamera = cameraObject.AddComponent<Camera>();
            displayCamera.enabled = true;
            displayCamera.cameraType = CameraType.Game;
            displayCamera.targetDisplay = 0;
            displayCamera.targetTexture = null;
            displayCamera.clearFlags = CameraClearFlags.Skybox;
            displayCamera.nearClipPlane = 0.1f;
            displayCamera.farClipPlane = 3000f;

            if (previewReference != null)
            {
                cameraObject.transform.SetPositionAndRotation(previewReference.transform.position,
                    previewReference.transform.rotation);
                displayCamera.fieldOfView = previewReference.fieldOfView;
            }
            else
            {
                cameraObject.transform.position = new Vector3(0f, 2f, -8f);
                cameraObject.transform.rotation = Quaternion.Euler(10f, 0f, 0f);
            }

            if (FindFirstObjectByType<AudioListener>() == null)
                cameraObject.AddComponent<AudioListener>();

            if (Application.isEditor || Debug.isDebugBuild)
                Debug.Log("[MainMenuController] Created fallback display camera for MainMenu because only preview/RT cameras were available.",
                    this);
        }

        private void Update()
        {
            _ = enablePointerFallbackWhenUiEventsFail;
            TryHandlePointerFallback();
        }

        private void OnDestroy()
        {
            var ss = FindFirstObjectByType<Zombera.Core.SaveSystem>();
            if (ss != null) ss.SaveListChanged -= RefreshLoadGameButtonState;

            if (characterCreatorPanel == null) return;

            characterCreatorPanel.SelectionConfirmed -= HandleCharacterCreationConfirmed;
            characterCreatorPanel.VisibilityChanged -= HandleCharacterCreatorVisibilityChanged;
        }

        public void Initialize()
        {
            if (IsInitialized) return;

            AutoResolveReferences();
            EnsureButtonsBound();

            // Ensure Save System is ready
            var sm = SaveManagerGateway.ResolveActive();
            if (sm != null && !sm.IsInitialized) sm.Initialize();
            var ss = FindFirstObjectByType<Zombera.Core.SaveSystem>();
            if (ss != null)
            {
                if (!ss.IsInitialized) ss.Initialize();
                ss.SaveListChanged -= RefreshLoadGameButtonState;
                ss.SaveListChanged += RefreshLoadGameButtonState;
            }

            if (!loadCharacterCreatorOnStartRequest) characterCreatorPanel?.Initialize();

            if (characterCreatorPanel != null)
            {
                characterCreatorPanel.SelectionConfirmed -= HandleCharacterCreationConfirmed;
                characterCreatorPanel.SelectionConfirmed += HandleCharacterCreationConfirmed;
                characterCreatorPanel.VisibilityChanged -= HandleCharacterCreatorVisibilityChanged;
                characterCreatorPanel.VisibilityChanged += HandleCharacterCreatorVisibilityChanged;
            }

            ForceHideCharacterCreatorPanelsAtMenuBoot();
            settingsPanel?.Hide();
            loadSavePanel?.Hide();
            EnsureUiClickAudioSource();
            RefreshLoadGameButtonState();
            Show();
            RefreshTitleVisibility();

            IsInitialized = true;
            }

        public void Show()
        {
            RefreshLoadGameButtonState();
            if (menuRoot != null) menuRoot.SetActive(true);
        }

        public void Hide()
        {
            if (menuRoot != null) menuRoot.SetActive(false);
        }

        // Split concerns are implemented in partial files.
    }
}