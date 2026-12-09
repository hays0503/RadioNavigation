using System;
using System.Collections.Generic;
using System.Reflection;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Core.AI.Behaviours;
using UBOAT.Game.Core.Serialization;
using UBOAT.Game.Scene;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.Scene.Characters;
using UBOAT.Game.Scene.Effects;
using UBOAT.Game.Scene.Entities;
using UBOAT.Game.Scene.Interactions;
using UBOAT.Game.Scene.Items;
using UBOAT.Game.Scene.Selectables;
using UnityEngine;
using Activator = UBOAT.Game.Scene.Characters.Activators.Activator;
using GameMainCamera = UBOAT.Game.Scene.Camera.MainCamera;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Mounts the 3D celestial navigation manual (M.Dv. Nr. 655 / F-Tafel VIII) and its
    /// FPP reading station onto PlayerShip's Navigation Table across all U-boat interiors
    /// (Type IIA/IID, VIIB/VIIC/VIIC41, IXA/IXC/IXC40). Survives boat swaps and reloads.
    /// </summary>
    public sealed class NavigationBookInstaller : MonoBehaviour
    {
        private const string RunnerName = "RadioNavBookInstaller";
        /// <summary>Per-volume object names and compiled book folder for one table station.</summary>
        private struct StationSpec
        {
            public NavigationTableBook Book;
            public string BookId;
            public string BookObjectName;
            public string SeatObjectName;
            public string SlotObjectName;
            public string CamAnchorName;
            public string DofAnchorName;
            public string AnimOriginName;
        }

        private static readonly StationSpec[] Stations =
        {
            new StationSpec
            {
                Book = NavigationTableBook.AstroManual,
                BookId = "astronav-ftafel",
                BookObjectName = DeskBookRig.AstroNavObjectName,
                SeatObjectName = "RadioNav_AstroBookSeat",
                SlotObjectName = "Slot: Read Astro Book",
                CamAnchorName = "RadioNav_AstroBookCamAnchor",
                DofAnchorName = "RadioNav_AstroBookDofTarget",
                AnimOriginName = "RadioNav_AstroBookAnimOrigin"
            },
            new StationSpec
            {
                Book = NavigationTableBook.Almanac,
                BookId = "nautisches-jahrbuch",
                BookObjectName = DeskBookRig.AlmanacObjectName,
                SeatObjectName = "RadioNav_AlmanacSeat",
                SlotObjectName = "Slot: Read Almanac",
                CamAnchorName = "RadioNav_AlmanacCamAnchor",
                DofAnchorName = "RadioNav_AlmanacDofTarget",
                AnimOriginName = "RadioNav_AlmanacAnimOrigin"
            },
            new StationSpec
            {
                Book = NavigationTableBook.Logbook,
                BookId = "sight-logbook",
                BookObjectName = DeskBookRig.LogbookObjectName,
                SeatObjectName = "RadioNav_LogbookSeat",
                SlotObjectName = "Slot: Read Logbook",
                CamAnchorName = "RadioNav_LogbookCamAnchor",
                DofAnchorName = "RadioNav_LogbookDofTarget",
                AnimOriginName = "RadioNav_LogbookAnimOrigin"
            }
        };
        private const float PollIntervalSeconds = 0.5f;
        private const float DeferredExitRetryIntervalSeconds = 0.25f;
        private const float MaxTransitionPauseSeconds = 1.5f;
        private const int InteriorLayer = 23;

        private static bool reflectionInitialized;
        private static FieldInfo interactableSlotsField;
        private static FieldInfo interactableMaxCharactersField;
        private static FieldInfo interactableOrderedSlotsField;
        private static FieldInfo interactableWorkerInteractablesField;
        private static FieldInfo slotAnimatorParamField;
        private static FieldInfo slotInteractionTypeField;
        private static FieldInfo slotTeleportLocationField;
        private static FieldInfo slotAlignModeField;
        private static FieldInfo slotAgentModeField;
        private static FieldInfo slotTriggerAnimField;
        private static FieldInfo slotMinTimeField;
        private static FieldInfo slotProvidesPerfField;
        private static FieldInfo slotDisabledInteractablesField;
        private static FieldInfo slotSynchronizedAnimatorsField;
        private static FieldInfo highlightStyleField;
        private static FieldInfo highlightRenderersField;
        private static FieldInfo selectableHighlightField;
        private static FieldInfo selectableTypeField;
        private static FieldInfo selectableTriggersField;
        private static FieldInfo selectableAcceptInputField;
        private static FieldInfo selectablePriorityField;
        internal const int SeatSelectablePriority = 1;
        private static FieldInfo activatorBannerPointField;
        private static FieldInfo activatorSectionBannerPointField;

        private static readonly RadioDFPendingCameraExit<object, GenericCameraController, PlayableCharacter> pendingCameraExit =
            new RadioDFPendingCameraExit<object, GenericCameraController, PlayableCharacter>();

        private SavesManager savesManager;
        private bool isSaveLoading;
        private PlayerShip lastInstalledShip;
        private Transform lastInstalledTable;
        private float nextPollTime;

        internal static void ScheduleDeferredCameraExit(
            object proxy,
            GenericCameraController controller,
            PlayableCharacter character,
            Action onAbortedHandoffRestore = null)
        {
            pendingCameraExit.Arm(proxy, controller, character, onAbortedHandoffRestore);
        }

        internal static void ClearDeferredCameraExit()
        {
            pendingCameraExit.Clear();
        }

        internal static void EnsureRunning()
        {
            GameObject existing = GameObject.Find(RunnerName);
            if (existing.IsNotNull())
            {
                if (existing.GetComponent<NavigationBookInstaller>().IsNotNull())
                    return;

                existing.SetActive(false);
                Object.Destroy(existing);
            }

            GameObject go = new GameObject(RunnerName);
            go.hideFlags |= HideFlags.DontSaveInBuild;
            go.AddComponent<NavigationBookInstaller>();
        }

        public void Start()
        {
            InstallSaveHooks();
            nextPollTime = 0f;
            TryInstallOnCurrentShip();
        }

        public void Update()
        {
            StepDeferredCameraExit();
            if (Time.unscaledTime < nextPollTime)
                return;
            nextPollTime = Time.unscaledTime + PollIntervalSeconds;
            TryInstallOnCurrentShip();
        }

        public void OnDestroy()
        {
            UninstallSaveHooks();
            ClearDeferredCameraExit();
        }

        private void InstallSaveHooks()
        {
            SavesManager resolved = ScriptableObjectSingleton.LoadSingleton<SavesManager>();
            if (resolved == null || resolved == savesManager)
                return;
            UninstallSaveHooks();
            PurgeSaveHandler(resolved, "LoadingInitialization", nameof(OnLoadingInitialization));
            PurgeSaveHandler(resolved, "Loaded", nameof(OnLoaded));
            PurgeSaveHandler(resolved, "SavingStarted", nameof(OnSavingStarted));
            resolved.LoadingInitialization += OnLoadingInitialization;
            resolved.Loaded += OnLoaded;
            resolved.SavingStarted += OnSavingStarted;
            savesManager = resolved;
        }

        private void UninstallSaveHooks()
        {
            if (savesManager == null)
                return;
            savesManager.LoadingInitialization -= OnLoadingInitialization;
            savesManager.Loaded -= OnLoaded;
            savesManager.SavingStarted -= OnSavingStarted;
            savesManager = null;
        }

        private void OnLoadingInitialization()
        {
            isSaveLoading = true;
            NavigationBookController[] ctrls = Object.FindObjectsOfType<NavigationBookController>();
            for (int i = 0; i < ctrls.Length; i++)
                ctrls[i].OnDisable();
        }

        private void OnLoaded(Queue<Action> queue)
        {
            isSaveLoading = true;
            if (queue == null)
                isSaveLoading = false;
            else
                queue.Enqueue(() => queue.Enqueue(() => isSaveLoading = false));
        }

        private void OnSavingStarted()
        {
            NavigationBookController[] ctrls = Object.FindObjectsOfType<NavigationBookController>();
            for (int i = 0; i < ctrls.Length; i++)
                ctrls[i].LeaveBeforeSaving();
        }

        private static void PurgeSaveHandler(SavesManager target, string eventName, string method)
        {
            FieldInfo field = typeof(SavesManager).GetField(eventName, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null)
                return;
            field.SetValue(target, SceneEventHandlerPurge.RemoveAll(
                field.GetValue(target) as Delegate, typeof(NavigationBookInstaller).FullName, method));
        }

        private static void StepDeferredCameraExit()
        {
            if (!pendingCameraExit.IsArmed)
                return;

            GameMainCamera mainCam = GameMainCamera.Instance;
            SavesManager saves = GetService<SavesManager>();
            pendingCameraExit.Step(
                proxy => IsProxyStillActiveInGeneric(mainCam, proxy),
                ctrl => IsGenericControllerEnabled(mainCam, ctrl),
                () => IsSaveLoading(saves),
                () => RadioDirectionFinderController.IsHealthyTransitionAwayFromProxy(mainCam, pendingCameraExit.ActiveProxy),
                (ctrl, ch) => RetryExitFromGameCamera(mainCam, pendingCameraExit.ActiveProxy, ctrl, ch),
                Time.unscaledTime,
                DeferredExitRetryIntervalSeconds,
                MaxTransitionPauseSeconds);
        }

        private static bool IsSaveLoading(SavesManager saves)
        {
            if (saves == null)
                return false;
            return saves.IsLoading;
        }

        private static bool IsGenericControllerEnabled(GameMainCamera mainCam, GenericCameraController storedController)
        {
            GenericCameraController activeCtrl = storedController;
            if (activeCtrl == null)
            {
                if (mainCam != null)
                    activeCtrl = mainCam.GenericController;
            }
            if (activeCtrl == null)
                return false;
            return activeCtrl.Enabled;
        }

        private static bool IsProxyStillActiveInGeneric(GameMainCamera mainCam, object proxy)
        {
            return mainCam.IsNotNull() && RadioDirectionFinderController.IsProxyOwningGenericCamera(mainCam, proxy);
        }

        private static bool RetryExitFromGameCamera(
            GameMainCamera mainCam,
            object proxy,
            GenericCameraController storedController,
            PlayableCharacter character)
        {
            GenericCameraController activeCtrl = storedController ?? (mainCam.IsNotNull() ? mainCam.GenericController : null);
            bool exited = RadioDirectionFinderController.TryForceExitGameCamera(proxy, activeCtrl, character, false, false);
            if (exited)
                Debug.Log("[RadioNav][AstroBook] Completed deferred camera exit.");
            return exited;
        }

        private void TryInstallOnCurrentShip()
        {
            if (isSaveLoading || IsSaveLoading(GetService<SavesManager>()))
                return;

            IPlayerShipProxy proxy = GetService<IPlayerShipProxy>();
            PlayerShip ship = proxy != null ? proxy.CurrentShip : GetService<PlayerShip>();
            if (ship == null)
                return;
            if (ship.Interior != null)
                DeskLampRig.EnsureInstalled(ship.Interior.transform);

            NavigationTable navTable = ship.GetEquipment<NavigationTable>();
            if (navTable == null && ship.Interior != null)
                navTable = ship.Interior.GetComponentInChildren<NavigationTable>(true);
            if (navTable == null)
                return;
            if (!navTable.gameObject.activeInHierarchy)
                return;

            Transform tableTr = navTable.transform;
            if (ship == lastInstalledShip && tableTr == lastInstalledTable && HasCurrentStations(tableTr))
                return;

            InstallOnNavigationTable(tableTr);
            lastInstalledShip = ship;
            lastInstalledTable = tableTr;
        }

        private static bool HasCurrentStations(Transform navTable)
        {
            for (int i = 0; i < Stations.Length; i++)
            {
                if (!HasCurrentStation(navTable, Stations[i].SeatObjectName))
                    return false;
            }
            return true;
        }

        private static bool HasCurrentStation(Transform navTable, string seatObjectName)
        {
            Transform existingSeat = navTable.Find(seatObjectName);
            if (existingSeat == null)
                return false;
            if (!existingSeat.gameObject.activeInHierarchy)
                return false;
            NavigationBookController ctrl = existingSeat.GetComponent<NavigationBookController>();
            if (ctrl == null)
                return false;
            return ctrl.IsStationReady;
        }

        private static void InstallOnNavigationTable(Transform navTable)
        {
            EnsureReflectionFields();
            DestroyStaleChildren(navTable);

            BoxCollider tableBox = FindTabletopCollider(navTable);
            bool hasBox = tableBox != null;
            Vector3 c = Vector3.zero;
            Vector3 s = Vector3.zero;
            if (tableBox != null)
            {
                c = tableBox.center;
                s = tableBox.size;
            }
            for (int i = 0; i < Stations.Length; i++)
            {
                NavigationTableBookLayout layout = NavigationTableBookMath.ComputeTableLayout(
                    Stations[i].Book, hasBox, c.x, c.y, c.z, s.x, s.y, s.z, BookMeshBuilder.CoverThicknessM);
                InstallStation(navTable, Stations[i], layout);
            }
        }

        private static void InstallStation(Transform navTable, StationSpec spec, NavigationTableBookLayout layout)
        {
            Quaternion baseFacing = Quaternion.LookRotation(Vector3.left, Vector3.up);
            // Pile height comes from the desk stacking (one step per slot), so the rest pose sits on the tabletop.
            Vector3 restPos = new Vector3(layout.BookRestX, layout.BookOpenY, layout.BookRestZ);
            Quaternion restRot = baseFacing * Quaternion.Euler(0f, layout.BookRestYawDeg, 0f);
            Vector3 openPos = new Vector3(layout.BookOpenX, layout.BookOpenY, layout.BookOpenZ);
            Quaternion openRot = baseFacing * Quaternion.Euler(0f, layout.BookOpenYawDeg, 0f);

            DeskBookRig deskBook = DeskBookRig.InstallOnParent(
                navTable,
                spec.BookId,
                spec.BookObjectName,
                restPos,
                restRot,
                openPos,
                openRot);
            if (deskBook == null)
                return;
            deskBook.ConfigureTableDesk(
                (int)spec.Book,
                NavigationTableBookMath.RestPileStepY,
                new[]
                {
                    openPos,
                    new Vector3(layout.BookOpenX, layout.BookOpenY, layout.BookOpenAltZ),
                    new Vector3(layout.BookOpenX, layout.BookOpenY, layout.BookRestZ),
                },
                layout.TableMinX,
                layout.TableMaxX,
                layout.TableMinZ,
                layout.TableMaxZ);

            Transform camAnchor = CreateCameraAnchor(navTable, spec.CamAnchorName, layout);
            Transform dofAnchor = CreateChildTransform(
                navTable, spec.DofAnchorName, new Vector3(layout.DofX, layout.DofY, layout.DofZ), Quaternion.identity);
            Transform animOrigin = CreateChildTransform(
                navTable, spec.AnimOriginName, new Vector3(layout.StandX, layout.StandY, layout.StandZ), baseFacing);

            GameObject seatGo = new GameObject(spec.SeatObjectName);
            seatGo.hideFlags |= HideFlags.DontSaveInBuild;
            seatGo.layer = InteriorLayer;
            seatGo.transform.SetParent(navTable, false);
            seatGo.transform.localPosition = new Vector3(layout.BookRestX, layout.TableTopY, layout.BookRestZ);
            seatGo.transform.localRotation = restRot;
            seatGo.SetActive(false);

            BoxCollider clickCol = ConfigureSeatCollider(seatGo, layout);
            HighlightEffect highlight = ConfigureHighlight(seatGo, deskBook);
            InteractableSlot slot = CreateSlot(seatGo, spec.SlotObjectName, navTable, animOrigin);
            ConfigureInteractable(seatGo, slot);
            NavigationBookController bookCtrl = seatGo.AddComponent<NavigationBookController>();
            bookCtrl.Configure(camAnchor, dofAnchor, camAnchor.localRotation, deskBook, clickCol, spec.Book);
            ConfigureActivator(seatGo);
            ConfigureSelectable(seatGo, highlight);

            seatGo.SetActive(true);
            Debug.Log("[RadioNav][AstroBook] Installed 3D '" + spec.BookId + "' on Navigation Table");
        }

        private static Transform CreateCameraAnchor(Transform navTable, string name, NavigationTableBookLayout layout)
        {
            Vector3 eye = new Vector3(layout.EyeX, layout.EyeY, layout.EyeZ);
            Vector3 target = new Vector3(layout.TargetX, layout.TargetY, layout.TargetZ);
            Vector3 lookDir = target - eye;
            Quaternion lookRot = lookDir.sqrMagnitude > 1e-6f
                ? Quaternion.LookRotation(lookDir.normalized, Vector3.up)
                : Quaternion.LookRotation(Vector3.left, Vector3.up);
            return CreateChildTransform(navTable, name, eye, lookRot);
        }

        private static BoxCollider FindTabletopCollider(Transform navTable)
        {
            BoxCollider[] cols = navTable.GetComponents<BoxCollider>();
            BoxCollider best = null;
            float bestArea = 0f;
            for (int i = 0; i < cols.Length; i++)
            {
                BoxCollider col = cols[i];
                if (col.IsNull())
                    continue;
                float area = col.size.x * col.size.z;
                if (col.size.x >= 0.25f && col.size.z >= 0.45f && area > bestArea)
                {
                    bestArea = area;
                    best = col;
                }
            }
            return best;
        }

        private static void DestroyStaleChildren(Transform navTable)
        {
            for (int i = 0; i < Stations.Length; i++)
            {
                DestroyChildIfExists(navTable, Stations[i].SeatObjectName);
                DestroyChildIfExists(navTable, Stations[i].CamAnchorName);
                DestroyChildIfExists(navTable, Stations[i].DofAnchorName);
                DestroyChildIfExists(navTable, Stations[i].AnimOriginName);
                DeskBookRig.DestroyExisting(navTable, Stations[i].BookObjectName);
            }
        }

        private static void DestroyChildIfExists(Transform parent, string name)
        {
            if (parent == null)
                return;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform child = parent.GetChild(i);
                if (child == null || child.name != name)
                    continue;
                child.gameObject.SetActive(false);
                child.name = name + "_Stale";
                Object.Destroy(child.gameObject);
            }
        }

        private static Transform CreateChildTransform(Transform parent, string name, Vector3 localPos, Quaternion localRot)
        {
            GameObject go = new GameObject(name);
            go.hideFlags |= HideFlags.DontSaveInBuild;
            go.layer = InteriorLayer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            return go.transform;
        }

        private static BoxCollider ConfigureSeatCollider(GameObject seatGo, NavigationTableBookLayout layout)
        {
            BoxCollider col = seatGo.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, layout.SeatColliderCenterY, 0f);
            col.size = new Vector3(layout.SeatColliderSizeX, layout.SeatColliderSizeY, layout.SeatColliderSizeZ);
            col.isTrigger = false;
            return col;
        }

        private static HighlightEffect ConfigureHighlight(GameObject seatGo, DeskBookRig deskBook)
        {
            HighlightEffect.SetOutline(seatGo, 1.8f, new Color(0.95f, 0.75f, 0.25f, 1f), 0.25f);
            HighlightEffect highlight = seatGo.GetComponent<HighlightEffect>();
            SetFieldValue(highlightStyleField, highlight, "Device");
            Renderer[] renderers = deskBook.GetCoverHighlightRenderers();
            if (renderers.Length > 0)
                SetFieldValue(highlightRenderersField, highlight, renderers);
            return highlight;
        }

        private static InteractableSlot CreateSlot(GameObject seatGo, string slotName, Transform navTable, Transform animOrigin)
        {
            GameObject slotGo = new GameObject(slotName);
            slotGo.layer = InteriorLayer;
            slotGo.transform.SetParent(seatGo.transform, false);
            slotGo.transform.localPosition = Vector3.zero;
            slotGo.transform.localRotation = Quaternion.identity;

            string animParam = string.Empty;
            int interactionType = 0;
            ResolveTableSlotAnimation(navTable, out animParam, out interactionType);

            InteractableSlot slot = slotGo.AddComponent<InteractableSlot>();
            slot.DisabledSlots = new InteractableSlot[0];
            SetFieldValue(slotAnimatorParamField, slot, animParam);
            SetFieldValue(slotInteractionTypeField, slot, interactionType);
            SetFieldValue(slotTeleportLocationField, slot, animOrigin);
            SetFieldValue(slotAlignModeField, slot, AlignBehaviour.Mode.AlignPosition | AlignBehaviour.Mode.AlignRotation);
            SetFieldValue(slotTriggerAnimField, slot, false);
            SetFieldValue(slotMinTimeField, slot, 1000000f);
            SetFieldValue(slotProvidesPerfField, slot, false);
            SetFieldValue(slotDisabledInteractablesField, slot, new Interactable[0]);
            SetFieldValue(slotSynchronizedAnimatorsField, slot, new Animator[0]);
            if (slotAgentModeField != null)
            {
                object normalAgent = Enum.ToObject(slotAgentModeField.FieldType, 1);
                slotAgentModeField.SetValue(slot, normalAgent);
            }
            return slot;
        }

        private static void ResolveTableSlotAnimation(Transform navTable, out string animParam, out int interactionType)
        {
            animParam = string.Empty;
            interactionType = 0;
            Interactable tableInt = navTable.GetComponent<Interactable>();
            if (!tableInt.IsNotNull() || tableInt.Slots == null || tableInt.Slots.Length == 0)
                return;
            InteractableSlot first = tableInt.Slots[0];
            if (!first.IsNotNull())
                return;
            animParam = first.AnimatorParameter ?? string.Empty;
            interactionType = first.InteractionType;
        }

        private static void ConfigureInteractable(GameObject seatGo, InteractableSlot slot)
        {
            Interactable interactable = seatGo.AddComponent<Interactable>();
            SetFieldValue(interactableSlotsField, interactable, new InteractableSlot[] { slot });
            SetFieldValue(interactableMaxCharactersField, interactable, 1);
            SetFieldValue(interactableOrderedSlotsField, interactable, false);
            SetFieldValue(interactableWorkerInteractablesField, interactable, new Interactable[0]);
        }

        private static void ConfigureActivator(GameObject seatGo)
        {
            NavigationBookActivator activator = seatGo.AddComponent<NavigationBookActivator>();
            SetFieldValue(activatorBannerPointField, activator, seatGo.transform);
            SetFieldValue(activatorSectionBannerPointField, activator, seatGo.transform);
        }

        private static void ConfigureSelectable(GameObject seatGo, HighlightEffect highlight)
        {
            RaycastSelectable selectable = seatGo.AddComponent<RaycastSelectable>();
            SetFieldValue(selectableHighlightField, selectable, highlight);
            SetFieldValue(selectableTypeField, selectable, RaycastSelectable.SelectableType.Interactable);
            SetFieldValue(selectableTriggersField, selectable, RaycastSelectable.TriggersVisibility.FPP);
            SetFieldValue(selectableAcceptInputField, selectable, true);
            // The Navigation Table's own trigger (priority 0) spans the whole tabletop under the
            // books; at equal priority a ray that grazed a book edge picked the vanilla station.
            SetFieldValue(selectablePriorityField, selectable, SeatSelectablePriority);
        }

        private static void EnsureReflectionFields()
        {
            if (reflectionInitialized)
                return;
            reflectionInitialized = true;

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            interactableSlotsField = typeof(Interactable).GetField("slots", flags);
            interactableMaxCharactersField = typeof(Interactable).GetField("maxCharacters", flags);
            interactableOrderedSlotsField = typeof(Interactable).GetField("orderedCrewSlotsUse", flags);
            interactableWorkerInteractablesField = typeof(Interactable).GetField("workerInteractables", flags);

            slotAnimatorParamField = typeof(InteractableSlot).GetField("animatorParameter", flags);
            slotInteractionTypeField = typeof(InteractableSlot).GetField("interactionType", flags);
            slotTeleportLocationField = typeof(InteractableSlot).GetField("teleportLocation", flags);
            slotAlignModeField = typeof(InteractableSlot).GetField("alignMode", flags);
            slotAgentModeField = typeof(InteractableSlot).GetField("agentMode", flags);
            slotTriggerAnimField = typeof(InteractableSlot).GetField("triggerAnimation", flags);
            slotMinTimeField = typeof(InteractableSlot).GetField("minInteractionTime", flags);
            slotProvidesPerfField = typeof(InteractableSlot).GetField("providesPerformance", flags);
            slotDisabledInteractablesField = typeof(InteractableSlot).GetField("disabledInteractables", flags);
            slotSynchronizedAnimatorsField = typeof(InteractableSlot).GetField("synchronizedAnimators", flags);

            highlightStyleField = typeof(HighlightEffect).GetField("style", flags);
            highlightRenderersField = typeof(HighlightEffect).GetField("renderers", flags);

            selectableHighlightField = typeof(RaycastSelectable).GetField("highlightEffect", flags);
            selectableTypeField = typeof(RaycastSelectable).GetField("type", flags);
            selectableTriggersField = typeof(RaycastSelectable).GetField("triggersVisibility", flags);
            selectableAcceptInputField = typeof(RaycastSelectable).GetField("acceptUserInput", flags);
            selectablePriorityField = typeof(RaycastSelectable).GetField("priority", flags);

            activatorBannerPointField = typeof(Activator).GetField("bannerAttachmentPoint", flags);
            activatorSectionBannerPointField = typeof(Activator).GetField("sectionBannerAttachmentPoint", flags);
        }

        private static void SetFieldValue(FieldInfo field, object target, object value)
        {
            if (field != null && target != null)
                field.SetValue(target, value);
        }

        private static T GetService<T>() where T : class
        {
            InjectionFramework framework = InjectionFramework.Instance;
            return framework != null ? framework.GetInstance<T>() : null;
        }
    }
}
