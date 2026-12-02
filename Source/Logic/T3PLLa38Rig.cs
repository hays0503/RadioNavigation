using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Sandbox;
using UBOAT.Game.Scene.Effects;
using UBOAT.Game.Scene.Entities;
using UBOAT.Game.Scene.Items;
using UBOAT.Game.Scene.Utilities;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    internal static class T3PLLa38AssetLoader
    {
        private const string BundleFileName = "t3plla38";
        private static object loadedBundle;
        private static GameObject cachedPrefab;
        private static Shader cachedStubShader;

        internal static bool TryLoadAssets(out GameObject prefab, out Shader stubCutoutShader)
        {
            prefab = cachedPrefab;
            stubCutoutShader = cachedStubShader;
            if (prefab != null && stubCutoutShader != null)
                return true;

            try
            {
                Type bundleType = GameTypeCache.Resolve("UnityEngine.AssetBundle", "UnityEngine.AssetBundleModule");
                if (bundleType == null)
                    return false;

                object bundle = FindOrLoadBundle(bundleType);
                if (bundle == null)
                    return false;

                MethodInfo loadAsset = FindSingleArgMethod(bundleType, "LoadAsset", typeof(string));
                if (loadAsset == null)
                    return false;

                if (cachedPrefab == null)
                    cachedPrefab = loadAsset.Invoke(bundle, new object[] { "Assets/T3PLLa38/T3PLLa38.prefab" }) as GameObject;
                if (cachedStubShader == null)
                    cachedStubShader = loadAsset.Invoke(bundle, new object[] { "Assets/T3PLLa38/Shaders/RadioNav_StubCutout.shader" }) as Shader;

                prefab = cachedPrefab;
                stubCutoutShader = cachedStubShader;
                return prefab != null && stubCutoutShader != null;
            }
            catch (Exception ex)
            {
                Debug.LogError("[RadioNav][T3PLLa38] Bundle load failed: " + ex.Message);
                return false;
            }
        }

        private static MethodInfo FindSingleArgMethod(Type targetType, string name, Type argType)
        {
            MethodInfo[] methods = targetType.GetMethods(BindingFlags.Public | BindingFlags.Instance);
            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                if (m.IsGenericMethodDefinition || m.Name != name)
                    continue;
                ParameterInfo[] pars = m.GetParameters();
                if (pars.Length == 1 && pars[0].ParameterType == argType)
                    return m;
            }
            return null;
        }

        private static object FindOrLoadBundle(Type bundleType)
        {
            if (loadedBundle != null)
                return loadedBundle;

            MethodInfo getAll = bundleType.GetMethod("GetAllLoadedAssetBundles", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            if (getAll != null)
            {
                IEnumerable all = getAll.Invoke(null, null) as IEnumerable;
                if (all != null)
                {
                    foreach (object cand in all)
                    {
                        Object uo = cand as Object;
                        if (uo?.name == BundleFileName)
                        {
                            loadedBundle = cand;
                            return loadedBundle;
                        }
                    }
                }
            }

            string bundlePath = Path.Combine(Application.persistentDataPath, "Mods", "RadioNavigation", "T3PLLa38", BundleFileName);
            if (!File.Exists(bundlePath))
            {
                Debug.LogError("[RadioNav][T3PLLa38] AssetBundle missing: " + bundlePath);
                return null;
            }

            MethodInfo loadFromFile = bundleType.GetMethod("LoadFromFile", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
            if (loadFromFile == null)
                return null;

            loadedBundle = loadFromFile.Invoke(null, new object[] { bundlePath });
            return loadedBundle;
        }
    }

    /// <summary>
    /// Mounted 3D T3PLLa38 receiver rig: handles mechanical control actuation, emission glow,
    /// tube warm-up, autonomous batteries, live voltmeter, Post_Erde grounding, and direct SonneController drive.
    /// </summary>
    public sealed partial class T3PLLa38Rig : MonoBehaviour
    {
        internal const string RigObjectName = "RadioNav_T3PLLa38";
        private const int InteriorLayer = 23;
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        internal static T3PLLa38Rig Instance { get; private set; }

        private readonly Dictionary<Collider, T3ControlKind> colliderMap = new Dictionary<Collider, T3ControlKind>();
        private readonly List<Collider> controlColliders = new List<Collider>();
        private readonly Dictionary<string, Transform> nodes = new Dictionary<string, Transform>();

        private Material dialMat;
        private readonly List<MeshRenderer> hiddenTypeIIRadioRenderers = new List<MeshRenderer>();
        private RadioDFStubGlassCutout stockGlassCutout;
        private Material voltmeterMat;
        private Material filamentMat;
        private Material tubeGlassTemplateMat;
        private Material erdeNutMat;
        private Material erdeStudMat;
        private Material erdeLugMat;
        private Light dialLight;
        private Light tubeLightLeft;
        private Light tubeLightRight;
        private readonly T3TubeSlotVisual[] tubeSlotVisuals = new T3TubeSlotVisual[6];
        private readonly T3TubeSurfaceCutout tubeSurfaceCutout = new T3TubeSurfaceCutout();
        private readonly T3TubeAnimator tubeAnimator = new T3TubeAnimator();
        private Action playTubeSeatClickAction;
        private readonly List<Mesh> ownedTubeMeshes = new List<Mesh>();
        private readonly List<Material> ownedTubeMaterials = new List<Material>();
        private MeshRenderer combinedTubeFilamentRenderer;
        private MeshRenderer combinedTubeGlassRenderer;
        private MeshRenderer combinedTubeSurfaceRenderer;
        private bool tubeSlotVisualsBuilt;
        private bool tubeSlotsRightOnPositiveX = true;

        private bool powerOn;
        private float warmup01;
        private int bandIndex;
        private float dialBlenderDeg;
        private float volumeDeg;
        private float feedbackDeg;
        private float reglerPeilenDeg;
        private float reglerSeiteDeg = 60f;
        private bool seiteMode;
        private bool rundEmpfangOn = true;
        private float loopRelativeDeg;
        private float lastSyncedHeadingDeg = float.NaN;
        private float lastSyncedLoopLoss01 = float.NaN;
        private float hTrimmerDeg;
        private int battTestIndex;
        private bool groundConnected = true;
        private float heaterBattery01 = 1f;
        private float anodeBattery01 = 1f;
        private float shipPollTimer;
        private PlayerShip sampledShip;
        private bool cachedInPortDocked;
        private bool cachedDieselsRunning;
        private bool hasLastGameTime;
        private DateTime lastGameTimeUtc;
        private Sandbox lastSandboxInstance;
        private T3BatteryServiceResult capFeedbackResult;
        private float capFeedbackTimer;
        private bool sonneInitialSyncDone;
        private FunkpeilCompassRig compassRig;
        private readonly ExteriorLoopAntennaSync exteriorAntenna = new ExteriorLoopAntennaSync();
        private Transform postErdeNutVisual;
        private Transform postErdeStudVisual;
        private Transform postErdeLugVisual;
        private Vector3 postErdeNutTightLocalPos;
        private float postErdeFrontSignZ = -1f;
        private readonly List<Renderer> lidRenderers = new List<Renderer>();
        private Collider lidCollider;
        private bool lidAttached;
        private bool lidOpen = true;
        private bool doorTubesOpen;
        private int tubeConditions;
        private float screenGridHealth01 = 1f;
        private float tubeOverheatHours;
        private int tubeFeedbackSlot = -1;
        private T3TubeServiceResult tubeFeedbackResult;
        private float tubeFeedbackTimer;
        private bool equipmentOutage;
        private bool outageFlooded;
        private bool outageFireOrEvac;
        private bool outageRadioDamaged;
        private PlayerShip subscribedShip;
        private PlayerShipRadio subscribedRadio;
        private Compartment cachedCompartment;
        private Compartment subscribedCompartment;
        private float lastShockTime = -10f;
        private bool capBatteryOpen;
        private bool coverAntennaOpen;
        private float lidCurrentDeg = 162f;
        private float doorCurrentDeg;
        private float capCurrentDeg;
        private float coverCurrentDeg;
        private T3PLLa38AudioFx audioFx;
        private bool collidersActive;
        private bool crankMovedThisFrame;
        private float crankIdleTimerSec;
        private float crankHandleCurrentDeg;
        private PlayerShipInteriorLighting cachedInteriorLighting;
        private float currentRedLight01;
        private float currentBlueLight01;

        internal bool PowerOn => powerOn;
        internal int BandIndex => bandIndex;
        internal float DialBlenderDeg => dialBlenderDeg;
        internal bool IsGroundConnected => groundConnected;
        internal float HeaterBattery01 => heaterBattery01;
        internal float AnodeBattery01 => anodeBattery01;
        internal float FrontSignZ => postErdeFrontSignZ;
        internal float LoopRelativeDeg => loopRelativeDeg;
        internal bool HasCompassRig => compassRig.IsNotNull();
        internal float CurrentCursorPanelAngle => T3PLLa38ControlMath.DialDegToCursorPanelAngle(dialBlenderDeg);
        internal float CurrentFrequencyKHz => DialConfig.AngleToFrequency(CurrentCursorPanelAngle + Constants.CursorOffsetDeg, bandIndex);
        internal float CurrentTrueBearingDeg => T3PLLa38DfMath.ComputeTrueBearingDeg(ResolveIndicatedGyroHeadingDeg(), loopRelativeDeg);

        internal bool IsTubeFaulty(int tubeIndex)
        {
            return tubeIndex >= 0 && tubeIndex < 6
                && T3PLLa38ControlMath.GetTubeCondition(tubeConditions, tubeIndex) != T3TubeCondition.Working;
        }

        internal void PlayPlotFeedbackSound()
        {
            audioFx?.Play(T3MechanicalSoundKind.RotaryDetent);
        }

        internal T3PLLa38DfSnapshot CurrentDfSnapshot
        {
            get
            {
                return new T3PLLa38DfSnapshot
                {
                    RundEmpfangOn = rundEmpfangOn,
                    SeiteMode = seiteMode,
                    ReglerPeilenDeg = reglerPeilenDeg,
                    ReglerSeiteDeg = reglerSeiteDeg,
                    CoverAntennaOpen = coverAntennaOpen,
                    BandIndex = bandIndex,
                    LoopRelativeDeg = loopRelativeDeg,
                    ShipCourseDeg = ResolvePhysicalHullHeadingDeg(),
                    LoopSubmergenceLoss01 = ResolveLoopLoss01()
                };
            }
        }

        internal static T3PLLa38Rig Install(Transform radioRoom, T3StubCutoutBoxes boxes)
        {
            if (radioRoom == null)
                return null;

            GameObject prefab;
            Shader stubShader;
            if (!T3PLLa38AssetLoader.TryLoadAssets(out prefab, out stubShader))
                return null;

            Transform old = radioRoom.Find(RigObjectName);
            if (old != null)
            {
                T3PLLa38Rig oldRig = old.GetComponent<T3PLLa38Rig>();
                oldRig?.DetachAsActiveOwner();
                oldRig?.RestoreTypeIIRadio();
                oldRig?.RestoreStockGlass();
                old.gameObject.SetActive(false);
                Object.Destroy(old.gameObject);
            }

            GameObject go = Object.Instantiate(prefab, radioRoom, false);
            go.name = RigObjectName;
            go.hideFlags |= HideFlags.DontSaveInBuild;
            go.transform.localPosition = new Vector3(boxes.MountX, boxes.MountY, boxes.MountZ);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one * boxes.MountScale;
            SetLayerRecursive(go.transform, InteriorLayer);

            T3PLLa38Rig rig = go.AddComponent<T3PLLa38Rig>();
            rig.Initialize(radioRoom, stubShader);
            if (radioRoom.name == "Radio.")
                rig.HideTypeIIRadio(radioRoom);
            else
                rig.stockGlassCutout = RadioDFStubGlassCutout.TryApply(radioRoom, boxes);
            return rig;
        }

        private void RestoreStockGlass()
        {
            stockGlassCutout?.Dispose();
            stockGlassCutout = null;
        }

        private void HideTypeIIRadio(Transform mount)
        {
            foreach (string name in new[] { "Radio", "Radio Glass", "Radio Indicator 01", "Radio Meter" })
            {
                Transform part = mount.Find(name);
                MeshRenderer renderer = part.IsNotNull() ? part.GetComponent<MeshRenderer>() : null;
                if (renderer == null)
                    continue;
                if (renderer.forceRenderingOff)
                    continue;
                renderer.forceRenderingOff = true;
                hiddenTypeIIRadioRenderers.Add(renderer);
            }
        }

        private void RestoreTypeIIRadio()
        {
            foreach (MeshRenderer renderer in hiddenTypeIIRadioRenderers)
            {
                if (renderer.IsNotNull())
                    renderer.forceRenderingOff = false;
            }
            hiddenTypeIIRadioRenderers.Clear();
        }

        internal T3PLLa38SaveSnapshot CaptureSaveState()
        {
            return new T3PLLa38SaveSnapshot
            {
                PowerOn = powerOn,
                BandIndex = bandIndex,
                DialBlenderDeg = dialBlenderDeg,
                VolumeDeg = volumeDeg,
                FeedbackDeg = feedbackDeg,
                HeaterBattery01 = heaterBattery01,
                AnodeBattery01 = anodeBattery01,
                HTrimmerDeg = hTrimmerDeg,
                BattTestIndex = battTestIndex,
                GroundConnected = groundConnected,
                RundEmpfangOn = rundEmpfangOn,
                SeiteMode = seiteMode,
                ReglerPeilenDeg = reglerPeilenDeg,
                ReglerSeiteDeg = reglerSeiteDeg,
                LoopRelativeDeg = loopRelativeDeg,
                LidAttached = lidAttached,
                LidOpen = lidOpen,
                DoorTubesOpen = doorTubesOpen,
                CoverAntennaOpen = coverAntennaOpen,
                CapBatteryOpen = capBatteryOpen,
                Warmup01 = warmup01,
                TubeConditions = tubeConditions,
                ScreenGridHealth01 = screenGridHealth01,
            };
        }

        internal void RestoreSaveState(T3PLLa38SaveSnapshot state)
        {
            powerOn = state.PowerOn;
            bandIndex = state.BandIndex;
            dialBlenderDeg = state.DialBlenderDeg;
            volumeDeg = state.VolumeDeg;
            feedbackDeg = state.FeedbackDeg;
            heaterBattery01 = state.HeaterBattery01;
            anodeBattery01 = state.AnodeBattery01;
            hTrimmerDeg = state.HTrimmerDeg;
            battTestIndex = state.BattTestIndex;
            groundConnected = state.GroundConnected;
            rundEmpfangOn = state.RundEmpfangOn;
            seiteMode = state.SeiteMode;
            reglerPeilenDeg = state.ReglerPeilenDeg;
            reglerSeiteDeg = state.ReglerSeiteDeg;
            loopRelativeDeg = state.LoopRelativeDeg;
            lidAttached = state.LidAttached;
            lidOpen = state.LidOpen;
            doorTubesOpen = state.DoorTubesOpen;
            coverAntennaOpen = state.CoverAntennaOpen;
            capBatteryOpen = state.CapBatteryOpen;
            warmup01 = state.Warmup01;
            tubeConditions = state.TubeConditions;
            screenGridHealth01 = state.ScreenGridHealth01;
            tubeOverheatHours = 0f;
            tubeFeedbackSlot = -1;
            tubeFeedbackTimer = 0f;
            equipmentOutage = false;
            hasLastGameTime = false;
            shipPollTimer = 0f;
            capFeedbackTimer = 0f;
            crankMovedThisFrame = false;
            crankIdleTimerSec = 0f;
            crankHandleCurrentDeg = 0f;
            sonneInitialSyncDone = false;
            ApplyLidVisibility();
            UpdatePostErdeVisual();
            tubeAnimator.ResetAll(tubeSlotVisuals);
            ApplyAllTransformsImmediate();
            SetLoopRelativeDeg(loopRelativeDeg);
            SyncElectricsToBus();
            TryPushFullStateToSonne();
        }

        internal void DetachAsActiveOwner()
        {
            if (ReferenceEquals(Instance, this))
                Instance = null;
        }

        private void Initialize(Transform radioRoom, Shader stubCutoutShader)
        {
            Instance = this;
            RadioPowerBus.ClaimOwnership(this);
            audioFx = new T3PLLa38AudioFx(transform);
            cachedCompartment = radioRoom != null ? radioRoom.GetComponentInParent<Compartment>() : null;
            CacheNodesAndColliders();
            CloneEmissiveMaterials();
            BuildTubeVisuals(stubCutoutShader);
            ConfigureLightingAndProbes(radioRoom);
            BuildPostErdeInteractive();
            SetCollidersEnabled(false);

            volumeDeg = T3PLLa38ControlMath.VolumeMaxDeg;
            feedbackDeg = 0f;
            bandIndex = 1;
            SyncElectricsToBus();
            TryPushFullStateToSonne();
            ApplyAllTransformsImmediate();
        }

        public void OnDestroy()
        {
            if ((gameObject.hideFlags & HideFlags.DontSaveInBuild) == 0)
                return; // A legacy deserialized rig never owned these resources.
            UnsubscribeDamageEvents();
            RestoreTypeIIRadio();
            RestoreStockGlass();
            if (ReferenceEquals(Instance, this))
                Instance = null;
            audioFx?.Dispose();
            audioFx = null;
            cachedInteriorLighting = null;
            cachedCompartment = null;
            exteriorAntenna.Reset();
            RadioPowerBus.ReleaseOwnershipAndReset(this);
            DestroyMaterial(ref dialMat);
            DestroyMaterial(ref voltmeterMat);
            DestroyMaterial(ref filamentMat);
            DestroyMaterial(ref erdeNutMat);
            DestroyMaterial(ref erdeStudMat);
            DestroyMaterial(ref erdeLugMat);
            DestroyOwnedObjects(ownedTubeMaterials);
            DestroyOwnedObjects(ownedTubeMeshes);
        }

        internal void AttachCompassRig(FunkpeilCompassRig rig)
        {
            compassRig = rig;
            if (rig == null)
                return;

            Collider wheelCol = rig.WheelCollider;
            if (wheelCol != null && !colliderMap.ContainsKey(wheelCol))
            {
                colliderMap[wheelCol] = T3ControlKind.LoopAzimuth;
                controlColliders.Add(wheelCol);
                ApplyColliderStates();
            }

            rig.SetLoopAngle(loopRelativeDeg);
            UpdateLighting();
            PushDfStateToSonne();
        }

        public void Update()
        {
            if (!RadioPowerBus.IsActiveOwner(this))
                return;

            if (!sonneInitialSyncDone)
                TryPushFullStateToSonne();

            bool effectivePower = powerOn && !equipmentOutage;
            float targetWarm = effectivePower ? 1f : 0f;
            float rate = effectivePower ? 0.28f : 1.3f;
            if (Math.Abs(warmup01 - targetWarm) > 0.001f)
                warmup01 = Mathf.MoveTowards(warmup01, targetWarm, rate * Time.unscaledDeltaTime);

            StepFeedbackTimers();

            StepShipAndBatteries();
            SyncElectricsToBus();
            SyncHeadingAndDfIfChanged();
            StepDoorHinges();
            StepCrankHandle();
            StepInteriorLightingAdapt();
            UpdateVoltmeterNeedle();
            UpdateLighting(Time.unscaledDeltaTime);
        }

        public void LateUpdate()
        {
            if (RadioPowerBus.IsActiveOwner(this))
                exteriorAntenna.SyncAnimatedVisual(loopRelativeDeg, Time.unscaledDeltaTime);
        }

        internal void SetCollidersEnabled(bool enabledState)
        {
            collidersActive = enabledState;
            if (!enabledState)
            {
                crankMovedThisFrame = false;
                crankIdleTimerSec = 0f;
            }
            ApplyColliderStates();
        }

        private void ApplyColliderStates()
        {
            for (int i = 0; i < controlColliders.Count; i++)
            {
                Collider col = controlColliders[i];
                if (col == null)
                    continue;
                T3ControlKind kind;
                if (!colliderMap.TryGetValue(col, out kind))
                    kind = T3ControlKind.None;
                col.enabled = T3PLLa38ControlMath.IsControlColliderEnabled(
                    collidersActive, lidAttached, lidOpen, col == lidCollider, kind)
                    && (doorTubesOpen || T3PLLa38ControlMath.GetTubeIndex(kind) < 0);
            }
        }

        internal bool TryResolveControl(Collider col, out T3ControlKind kind)
        {
            if (col == null)
            {
                kind = T3ControlKind.None;
                return false;
            }
            return colliderMap.TryGetValue(col, out kind)
                && (T3PLLa38ControlMath.GetTubeIndex(kind) < 0 || doorCurrentDeg >= 80f);
        }

        internal void AdjustContinuous(T3ControlKind kind, float deltaNorm)
        {
            AdjustContinuous(kind, deltaNorm, false);
        }

        internal void AdjustContinuous(T3ControlKind kind, float deltaNorm, bool isWheel)
        {
            if (HandleDialOrCrankAdjust(kind, deltaNorm))
                return;
            if (kind == T3ControlKind.Volume)
            {
                SetVolumeDeg(volumeDeg + deltaNorm * 160f, true);
                return;
            }
            if (kind == T3ControlKind.Feedback)
            {
                SetFeedbackDeg(feedbackDeg + deltaNorm * 150f, true);
                return;
            }
            if (kind == T3ControlKind.ReglerPeilen)
            {
                reglerPeilenDeg = T3PLLa38ControlMath.Clamp(reglerPeilenDeg + deltaNorm * 160f, -T3PLLa38ControlMath.ReglerPeilenMaxDeg, T3PLLa38ControlMath.ReglerPeilenMaxDeg);
                ApplyBlenderY("Ctrl_Regler_Peilen", reglerPeilenDeg);
                PushDfStateToSonne();
                return;
            }
            if (kind == T3ControlKind.ReglerSeite)
            {
                reglerSeiteDeg = T3PLLa38ControlMath.Clamp(reglerSeiteDeg + deltaNorm * 220f, 0f, T3PLLa38ControlMath.ReglerSeiteMaxDeg);
                ApplyBlenderY("Ctrl_Regler_Seite", reglerSeiteDeg);
                PushDfStateToSonne();
                return;
            }
            if (kind == T3ControlKind.LoopAzimuth)
            {
                SetLoopRelativeDeg(loopRelativeDeg + T3PLLa38DfMath.ComputeLoopStepDeg(deltaNorm, isWheel));
                return;
            }
            if (kind == T3ControlKind.HTrimmer)
            {
                hTrimmerDeg = T3PLLa38ControlMath.Clamp(hTrimmerDeg + deltaNorm * 160f, T3PLLa38ControlMath.HTrimmerMinDeg, T3PLLa38ControlMath.HTrimmerMaxDeg);
                ApplyBlenderY("Ctrl_H_Trimmer", hTrimmerDeg);
            }
        }

        private bool HandleDialOrCrankAdjust(T3ControlKind kind, float deltaNorm)
        {
            if (kind != T3ControlKind.DialCursor && kind != T3ControlKind.TuningCrank)
                return false;
            float scale = kind == T3ControlKind.TuningCrank ? 22f : 145f;
            float nextDialDeg;
            bool moved = T3PLLa38ControlMath.AdvanceDialWithMotion(dialBlenderDeg, deltaNorm * scale, out nextDialDeg);
            if (kind == T3ControlKind.TuningCrank && moved)
                crankMovedThisFrame = true;
            if (moved)
                SetDialFrom3D(nextDialDeg);
            return true;
        }

        internal void ClickOrStepControl(T3ControlKind kind, int stepDir)
        {
            int tube = T3PLLa38ControlMath.GetTubeIndex(kind);
            if (tube >= 0)
            {
                HandleTubeClick(tube);
                return;
            }
            if (TryStepSelectorOrSwitch(kind, stepDir))
            {
                audioFx?.PlayForControl(kind);
                return;
            }
            ToggleCoverOrDoor(kind);
        }

        private void StepFeedbackTimers()
        {
            float dt = Time.unscaledDeltaTime;
            if (capFeedbackTimer > 0f)
            {
                capFeedbackTimer -= dt;
                if (capFeedbackTimer <= 0f)
                {
                    capFeedbackTimer = 0f;
                    capFeedbackResult = T3BatteryServiceResult.CloseCap;
                }
            }
            if (tubeFeedbackTimer > 0f)
            {
                tubeFeedbackTimer -= dt;
                if (tubeFeedbackTimer <= 0f)
                {
                    tubeFeedbackTimer = 0f;
                    tubeFeedbackSlot = -1;
                }
            }
        }

        private void HandleTubeClick(int tube)
        {
            if (!doorTubesOpen || tubeAnimator.IsSwapping(tube))
                return;

            T3TubeCondition condition = T3PLLa38ControlMath.GetTubeCondition(tubeConditions, tube);
            PlayerShip ship = ResolveCurrentPlayerShip();
            SampleDockAndDieselState(ship);
            T3TubeServiceResult action = T3PLLa38ElectricsMath.EvaluateTubeServiceAction(
                powerOn, condition, cachedInPortDocked, HasShipReplacementPart(ship));

            if (action == T3TubeServiceResult.AlreadyWorking)
                return;

            if (action == T3TubeServiceResult.Replaced)
            {
                if (!cachedInPortDocked && !TryConsumeShipReplacementPart(ship))
                {
                    action = T3TubeServiceResult.NeedSpareParts;
                }
                else
                {
                    tubeConditions = T3PLLa38ControlMath.SetTubeCondition(tubeConditions, tube, T3TubeCondition.Working);
                    tubeAnimator.TriggerSwap(tube, condition);
                    SyncElectricsToBus();
                    UpdateVoltmeterNeedle();
                    UpdateLighting();
                    audioFx?.Play(T3MechanicalSoundKind.BindingPost);
                }
            }

            tubeFeedbackSlot = tube;
            tubeFeedbackResult = action;
            tubeFeedbackTimer = 4f;
        }

        private bool TryStepSelectorOrSwitch(T3ControlKind kind, int stepDir)
        {
            if (kind == T3ControlKind.PowerSwitch)
            {
                SetPowerFrom3D(!powerOn, true);
                return true;
            }
            if (kind == T3ControlKind.BandSelector)
            {
                SetBandFrom3D((bandIndex + (stepDir >= 0 ? 1 : -1) + 5) % 5);
                return true;
            }
            if (kind == T3ControlKind.BattRohrenSwitch)
            {
                int len = T3PLLa38ControlMath.BattTestAnglesBlenderDeg.Length;
                battTestIndex = (battTestIndex + (stepDir >= 0 ? 1 : -1) + len) % len;
                ApplyBlenderY("Ctrl_Batterie_Rohren", T3PLLa38ControlMath.BattTestAnglesBlenderDeg[battTestIndex]);
                return true;
            }
            if (kind == T3ControlKind.RundEmpfang)
            {
                rundEmpfangOn = !rundEmpfangOn;
                ApplyBlenderZ("Ctrl_Rund_Empfang", T3PLLa38ControlMath.ComputeRundSwitchBlenderDeg(rundEmpfangOn));
                PushDfStateToSonne();
                return true;
            }
            if (kind == T3ControlKind.SeitePeilen)
            {
                seiteMode = !seiteMode;
                ApplyBlenderY("Ctrl_Seite_Peilen", T3PLLa38ControlMath.ComputeSeitePeilenBlenderDeg(seiteMode));
                PushDfStateToSonne();
                return true;
            }
            if (kind == T3ControlKind.GroundPost)
            {
                groundConnected = !groundConnected;
                SyncElectricsToBus();
                UpdatePostErdeVisual();
                return true;
            }
            return false;
        }

        private void ToggleCoverOrDoor(T3ControlKind kind)
        {
            if (kind == T3ControlKind.LidFront)
            {
                ToggleFrontLid();
                audioFx?.PlayForControl(kind);
                return;
            }
            if (kind == T3ControlKind.DoorTubes)
            {
                doorTubesOpen = !doorTubesOpen;
                if (doorTubesOpen && lidAttached && !lidOpen)
                {
                    lidOpen = true;
                }
                ApplyColliderStates();
                audioFx?.PlayForControl(kind);
                return;
            }
            if (kind == T3ControlKind.CapBattery)
            {
                HandleCapBatteryClick();
            }
            else if (kind == T3ControlKind.CoverTopAntenna)
            {
                coverAntennaOpen = !coverAntennaOpen;
                PushDfStateToSonne();
                audioFx?.PlayForControl(kind);
            }
        }

        private void HandleCapBatteryClick()
        {
            if (!capBatteryOpen)
            {
                capBatteryOpen = true;
                capFeedbackTimer = 0f;
                audioFx?.PlayForControl(T3ControlKind.CapBattery);
                return;
            }

            PlayerShip ship = ResolveCurrentPlayerShip();
            SampleDockAndDieselState(ship);
            T3BatteryServiceResult action = T3PLLa38ElectricsMath.EvaluateCapBatteryAction(
                powerOn, cachedInPortDocked, heaterBattery01, anodeBattery01,
                HasShipReplacementPart(ship), cachedDieselsRunning, screenGridHealth01);

            if (ShouldCloseCapOnRepeatClick(action))
            {
                capBatteryOpen = false;
                capFeedbackTimer = 0f;
                audioFx?.PlayForControl(T3ControlKind.CapBattery);
                return;
            }

            ApplyCapBatteryServiceAction(action, ship);
        }

        private bool ShouldCloseCapOnRepeatClick(T3BatteryServiceResult action)
        {
            if (action == T3BatteryServiceResult.CloseCap)
                return true;
            return capFeedbackTimer > 0f
                && capFeedbackResult == action
                && action != T3BatteryServiceResult.ServicedInPort
                && action != T3BatteryServiceResult.ReplacedAnodeWithSpare
                && action != T3BatteryServiceResult.RepairedScreenGridWithSpare
                && action != T3BatteryServiceResult.RechargedHeaterFromDiesels;
        }

        private void ApplyCapBatteryServiceAction(T3BatteryServiceResult action, PlayerShip ship)
        {
            if (action == T3BatteryServiceResult.ServicedInPort)
            {
                heaterBattery01 = 1f;
                anodeBattery01 = 1f;
                screenGridHealth01 = 1f;
                SyncElectricsToBus();
                audioFx?.Play(T3MechanicalSoundKind.BindingPost);
            }
            else if (action == T3BatteryServiceResult.RechargedHeaterFromDiesels)
            {
                heaterBattery01 = 1f;
                SyncElectricsToBus();
                audioFx?.Play(T3MechanicalSoundKind.BindingPost);
            }
            else if (action == T3BatteryServiceResult.RepairedScreenGridWithSpare)
            {
                if (TryConsumeShipReplacementPart(ship))
                {
                    screenGridHealth01 = 1f;
                    SyncElectricsToBus();
                    UpdateVoltmeterNeedle();
                    audioFx?.Play(T3MechanicalSoundKind.BindingPost);
                }
                else
                {
                    action = T3BatteryServiceResult.NoSparePartsForScreenGrid;
                }
            }
            else if (action == T3BatteryServiceResult.ReplacedAnodeWithSpare)
            {
                if (TryConsumeShipReplacementPart(ship))
                {
                    anodeBattery01 = 1f;
                    SyncElectricsToBus();
                    audioFx?.Play(T3MechanicalSoundKind.BindingPost);
                }
                else
                {
                    action = T3BatteryServiceResult.NoSparePartsForAnode;
                }
            }

            capFeedbackResult = action;
            capFeedbackTimer = 4f;
        }

        private void ToggleFrontLid()
        {
            if (!lidAttached)
            {
                doorTubesOpen = false;
                lidAttached = true;
                lidOpen = false;
                ApplyLidVisibility();
            }
            else if (!lidOpen)
            {
                lidOpen = true;
                ApplyColliderStates();
            }
            else
            {
                lidAttached = false;
                ApplyLidVisibility();
            }
        }

        private void TryPushFullStateToSonne()
        {
            if (!RadioPowerBus.IsActiveOwner(this))
                return;

            SonneController sonne = SonneController.Instance;
            if (sonne == null)
                return;

            sonneInitialSyncDone = true;
            PushTuningToSonne(sonne);
            sonne.SetVolumeSpinnerAngle(T3PLLa38ControlMath.SymmetricDegToSpinnerAngle(volumeDeg, T3PLLa38ControlMath.VolumeMaxDeg));
            sonne.SetFeedbackSpinnerAngle(T3PLLa38ControlMath.SymmetricDegToSpinnerAngle(feedbackDeg, T3PLLa38ControlMath.FeedbackMaxDeg));
            PublishDfState(sonne);
        }

        private float ResolvePhysicalHullHeadingDeg()
        {
            PlayerShip ship = ResolveCurrentPlayerShip();
            if (ship != null)
                return T3PLLa38DfMath.Normalize360(ship.transform.eulerAngles.y);
            return compassRig != null ? compassRig.CurrentHeadingDeg : 0f;
        }

        private float ResolveIndicatedGyroHeadingDeg()
        {
            if (compassRig != null)
                return compassRig.CurrentHeadingDeg;
            PlayerShip ship = ResolveCurrentPlayerShip();
            return ship != null ? T3PLLa38DfMath.Normalize360(ship.transform.eulerAngles.y) : 0f;
        }

        private void SetLoopRelativeDeg(float targetDeg)
        {
            loopRelativeDeg = T3PLLa38DfMath.Normalize360(targetDeg);
            compassRig?.SetLoopAngle(loopRelativeDeg);
            exteriorAntenna.Sync(ResolveCurrentPlayerShip(), loopRelativeDeg);
            PushDfStateToSonne();
        }

        private void SyncHeadingAndDfIfChanged()
        {
            float heading = ResolvePhysicalHullHeadingDeg();
            bool headingChanged = float.IsNaN(lastSyncedHeadingDeg)
                || Mathf.Abs(Mathf.DeltaAngle(lastSyncedHeadingDeg, heading)) > 0.1f;
            if (headingChanged)
                exteriorAntenna.Sync(ResolveCurrentPlayerShip(), loopRelativeDeg);

            float loss = ResolveLoopLoss01();
            bool lossChanged = float.IsNaN(lastSyncedLoopLoss01)
                || Mathf.Abs(lastSyncedLoopLoss01 - loss) >= 0.002f
                || ((loss == 0f || loss == 1f) && lastSyncedLoopLoss01 != loss);
            if (headingChanged || lossChanged)
                PushDfStateToSonne();
        }

        private void PushDfStateToSonne()
        {
            if (!RadioPowerBus.IsActiveOwner(this))
                return;
            SonneController sonne = SonneController.Instance;
            if (sonne != null)
                PublishDfState(sonne);
        }

        private void PublishDfState(SonneController sonne)
        {
            T3PLLa38DfSnapshot state = CurrentDfSnapshot;
            lastSyncedHeadingDeg = state.ShipCourseDeg;
            lastSyncedLoopLoss01 = state.LoopSubmergenceLoss01;
            sonne.SetDfState(state);
        }

        private float ResolveLoopLoss01()
        {
            return sampledShip.IsNotNull()
                ? 1f - T3PLLa38DfMath.ComputeLoopDepthGainFactor(
                    exteriorAntenna.IsLoopStowed, sampledShip.DeckDepth, bandIndex)
                : 0f;
        }

        private void PushTuningToSonne(SonneController sonne)
        {
            if (sonne == null || !RadioPowerBus.IsActiveOwner(this))
                return;

            float panelAngle = T3PLLa38ControlMath.DialDegToCursorPanelAngle(dialBlenderDeg);
            float freqKHz = DialConfig.AngleToFrequency(panelAngle + Constants.CursorOffsetDeg, bandIndex);
            sonne.OnFrequencyChanged(freqKHz, bandIndex);
        }

        internal void SetCursorPanelAngleForProbe(float panelAngle)
        {
            SetDialFrom3D(T3PLLa38ControlMath.CursorPanelAngleToDialDeg(panelAngle));
        }

        internal void SetBandForProbe(int index)
        {
            SetBandFrom3D(index);
        }

        internal void SetPowerForProbe(bool on)
        {
            SetPowerFrom3D(on, false);
        }

        internal void ProbeTriggerTubeShatter(int slot, bool powered)
        {
            int idx = T3PLLa38ControlMath.ClampInt(slot, 0, 5);
            tubeConditions = T3PLLa38ControlMath.SetTubeCondition(tubeConditions, idx, T3TubeCondition.Broken);
            tubeAnimator.TriggerShatter(idx, powered);
            UpdateLighting(0f);
            audioFx?.Play(T3MechanicalSoundKind.TubeShatter);
        }

        internal void ProbeTriggerTubeBurnout(int slot, bool powered)
        {
            int idx = T3PLLa38ControlMath.ClampInt(slot, 0, 5);
            tubeConditions = T3PLLa38ControlMath.SetTubeCondition(tubeConditions, idx, T3TubeCondition.BurnedOut);
            tubeAnimator.TriggerBurnout(idx, powered);
            UpdateLighting(0f);
            audioFx?.Play(T3MechanicalSoundKind.TubeBurnout);
        }

        internal void ProbeTriggerTubeSwap(int slot)
        {
            int idx = T3PLLa38ControlMath.ClampInt(slot, 0, 5);
            T3TubeCondition prev = T3PLLa38ControlMath.GetTubeCondition(tubeConditions, idx);
            if (prev == T3TubeCondition.Working)
                prev = T3TubeCondition.Broken;
            tubeConditions = T3PLLa38ControlMath.SetTubeCondition(tubeConditions, idx, T3TubeCondition.Working);
            tubeAnimator.TriggerSwap(idx, prev);
            UpdateLighting(0f);
            audioFx?.Play(T3MechanicalSoundKind.BindingPost);
        }

        internal void ProbeStepTubeAnim(float dt)
        {
            UpdateLighting(dt);
        }

        private void SetPowerFrom3D(bool on, bool allowStartupSurge)
        {
            powerOn = on;
            int beforeSurge = tubeConditions;
            bool surged = allowStartupSurge && on && !equipmentOutage
                && T3PLLa38ElectricsMath.TryApplyStartupSurgeBurnout(
                    true, warmup01, hTrimmerDeg, heaterBattery01, UnityEngine.Random.Range(0, 6), ref tubeConditions);
            ApplyBlenderZ("Ctrl_Power_Aus_Ein", T3PLLa38ControlMath.ComputePowerSwitchBlenderDeg(powerOn));
            SyncElectricsToBus();
            TryPushFullStateToSonne();
            if (surged)
            {
                TriggerFaultAnimations(beforeSurge, tubeConditions, true);
                UpdateVoltmeterNeedle();
                UpdateLighting();
                audioFx?.Play(T3MechanicalSoundKind.TubeBurnout);
            }
        }

        private void SetBandFrom3D(int index)
        {
            bandIndex = T3PLLa38ControlMath.ClampInt(index, 0, 4);
            ApplyBandTransform();
            PushTuningToSonne(SonneController.Instance);
            PushDfStateToSonne();
        }

        private void SetDialFrom3D(float targetDialDeg)
        {
            dialBlenderDeg = T3PLLa38ControlMath.Clamp(targetDialDeg, -T3PLLa38ControlMath.DialHalfSpanDeg, T3PLLa38ControlMath.DialHalfSpanDeg);
            ApplyDialTransform();
            PushTuningToSonne(SonneController.Instance);
        }

        private void SetVolumeDeg(float targetDeg, bool pushToMod)
        {
            volumeDeg = T3PLLa38ControlMath.Clamp(targetDeg, -T3PLLa38ControlMath.VolumeMaxDeg, T3PLLa38ControlMath.VolumeMaxDeg);
            ApplyBlenderY("Ctrl_Lautstaerke", volumeDeg);
            if (pushToMod && SonneController.Instance != null)
                SonneController.Instance.SetVolumeSpinnerAngle(T3PLLa38ControlMath.SymmetricDegToSpinnerAngle(volumeDeg, T3PLLa38ControlMath.VolumeMaxDeg));
        }

        private void SetFeedbackDeg(float targetDeg, bool pushToMod)
        {
            feedbackDeg = T3PLLa38ControlMath.Clamp(targetDeg, -T3PLLa38ControlMath.FeedbackMaxDeg, T3PLLa38ControlMath.FeedbackMaxDeg);
            ApplyBlenderY("Ctrl_Rueckkopplung", feedbackDeg);
            if (pushToMod && SonneController.Instance != null)
                SonneController.Instance.SetFeedbackSpinnerAngle(T3PLLa38ControlMath.SymmetricDegToSpinnerAngle(feedbackDeg, T3PLLa38ControlMath.FeedbackMaxDeg));
        }
    }
}
