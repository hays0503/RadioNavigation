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
    public sealed class T3PLLa38Rig : MonoBehaviour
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

        internal string FormatReadout(T3ControlKind kind, string language)
        {
            int tube = T3PLLa38ControlMath.GetTubeIndex(kind);
            if (tube >= 0)
            {
                T3TubeCondition cond = T3PLLa38ControlMath.GetTubeCondition(tubeConditions, tube);
                string baseText = T3PLLa38ControlMath.FormatTubeCondition(tube, cond, language);
                bool showFeedback = tubeFeedbackTimer > 0f && tubeFeedbackSlot == tube;
                string hint = T3PLLa38ElectricsMath.FormatTubeTooltipHint(
                    cond, powerOn, showFeedback, tubeFeedbackResult, language);
                return baseText + hint;
            }

            if (kind == T3ControlKind.LoopAzimuth)
            {
                T3HeadingSource src = compassRig.IsNotNull() ? compassRig.HeadingSource : T3HeadingSource.HullFallback;
                bool ru = string.Equals(language, "Russian", StringComparison.OrdinalIgnoreCase);
                return T3PLLa38DfMath.FormatLoopReadout(loopRelativeDeg, ResolveIndicatedGyroHeadingDeg(), language, src)
                    + (ru ? " [P: на карту]" : " [P: plot]");
            }
            string title = T3PLLa38ControlMath.GetControlLabel(kind, language);
            string detail = FormatControlValue(kind, language);
            return string.IsNullOrEmpty(detail) ? title : title + ": " + detail;
        }

        private string FormatControlValue(T3ControlKind kind, string language)
        {
            string tuning = FormatTuningOrLevelValue(kind);
            return tuning != null ? tuning : FormatSwitchOrDoorValue(kind, language);
        }

        private string FormatTuningOrLevelValue(T3ControlKind kind)
        {
            if (kind == T3ControlKind.DialCursor || kind == T3ControlKind.TuningCrank)
            {
                float panelAngle = T3PLLa38ControlMath.DialDegToCursorPanelAngle(dialBlenderDeg);
                float freq = DialConfig.AngleToFrequency(panelAngle + Constants.CursorOffsetDeg, bandIndex);
                return DialConfig.FormatFrequency(freq, bandIndex);
            }
            if (kind == T3ControlKind.Volume)
            {
                float volUnit = (volumeDeg / T3PLLa38ControlMath.VolumeMaxDeg + 1f) * 0.5f;
                return Mathf.RoundToInt(Mathf.Clamp01(volUnit) * 100f) + "%";
            }
            if (kind == T3ControlKind.Feedback)
            {
                float fbUnit = (feedbackDeg / T3PLLa38ControlMath.FeedbackMaxDeg + 1f) * 0.5f;
                return Mathf.RoundToInt(Mathf.Clamp01(fbUnit) * 100f) + "%";
            }
            if (kind == T3ControlKind.ReglerPeilen)
            {
                int deg = Mathf.RoundToInt(reglerPeilenDeg);
                return (deg > 0 ? "+" : string.Empty) + deg + "°";
            }
            if (kind == T3ControlKind.ReglerSeite)
                return T3PLLa38ControlMath.ComputeReglerSeiteScale(reglerSeiteDeg) + " / 20";
            if (kind == T3ControlKind.HTrimmer)
                return T3PLLa38ElectricsMath.ComputeEffectiveHeaterVolts(powerOn, hTrimmerDeg, heaterBattery01).ToString("F2") + " V";
            return null;
        }

        private string FormatSwitchOrDoorValue(T3ControlKind kind, string language)
        {
            if (kind == T3ControlKind.PowerSwitch)
                return (powerOn ? "EIN" : "AUS") + FormatOutageSuffix(language);
            if (kind == T3ControlKind.BandSelector) return T3PLLa38ControlMath.BandRoman[T3PLLa38ControlMath.ClampInt(bandIndex, 0, 4)];
            if (kind == T3ControlKind.BattRohrenSwitch)
                return FormatBattTestValue(language);
            if (kind == T3ControlKind.RundEmpfang) return rundEmpfangOn ? "Rundempfang" : "Peilen";
            if (kind == T3ControlKind.SeitePeilen) return seiteMode ? "Seite" : "Peilen";
            if (kind == T3ControlKind.GroundPost)
                return T3PLLa38ControlMath.FormatGroundState(groundConnected, language);
            if (kind == T3ControlKind.LidFront)
                return T3PLLa38ControlMath.FormatFrontLidState(lidAttached, lidOpen, language);
            if (kind == T3ControlKind.DoorTubes)
                return T3PLLa38ControlMath.FormatOpenState(doorTubesOpen, language);
            if (kind == T3ControlKind.CapBattery)
                return FormatCapBatteryState(language);
            if (kind == T3ControlKind.CoverTopAntenna)
                return T3PLLa38ControlMath.FormatOpenState(coverAntennaOpen, language);
            return string.Empty;
        }

        private string FormatOutageSuffix(string language)
        {
            return T3PLLa38ElectricsMath.FormatOutageStatusSuffix(
                equipmentOutage, outageFlooded, outageFireOrEvac, outageRadioDamaged, language);
        }

        private string FormatBattTestValue(string language)
        {
            int idx = T3PLLa38ControlMath.ClampInt(battTestIndex, 0, T3PLLa38ControlMath.BattTestNames.Length - 1);
            string name = T3PLLa38ControlMath.BattTestNames[idx];
            if (idx == 1 && screenGridHealth01 < 0.95f)
                name += " (" + Mathf.RoundToInt(screenGridHealth01 * 100f) + "%)";
            return name + FormatOutageSuffix(language);
        }

        private string FormatCapBatteryState(string language)
        {
            string doorState = T3PLLa38ControlMath.FormatOpenState(capBatteryOpen, language);
            if (!capBatteryOpen)
                return doorState;

            float vH = T3PLLa38ElectricsMath.ComputeHeaterBatteryVolts(heaterBattery01);
            float vA = T3PLLa38ElectricsMath.ComputeAnodeBatteryVolts(anodeBattery01);
            string sPart = screenGridHealth01 < 0.95f
                ? " / S " + Mathf.RoundToInt(screenGridHealth01 * 100f) + "%"
                : string.Empty;
            string voltages = doorState + " (" + vH.ToString("F1") + "V / " + Mathf.RoundToInt(vA) + "V" + sPart + ")";
            if (capFeedbackTimer > 0f)
            {
                string note = T3PLLa38ElectricsMath.FormatBatteryServiceFeedback(capFeedbackResult, language);
                if (!string.IsNullOrEmpty(note))
                    return voltages + " \u2014 " + note;
            }
            return voltages;
        }

        private void CacheNodesAndColliders()
        {
            Transform[] all = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Transform t = all[i];
                if (!nodes.ContainsKey(t.name))
                    nodes[t.name] = t;
                RegisterColliderNode(t);
            }

            Transform lidNode;
            if (nodes.TryGetValue("Lid_Front", out lidNode) && lidNode != null)
            {
                Renderer[] rList = lidNode.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < rList.Length; i++)
                    lidRenderers.Add(rList[i]);
            }
            ApplyLidVisibility();
            RegisterTubeInspectionZones();
        }

        private void RegisterTubeInspectionZones()
        {
            Transform tubes;
            if (!nodes.TryGetValue("Chassis_Assembly_Tubes_Surface", out tubes) || tubes == null)
                return;

            // In the bundle's tube mesh space, positive X is the left end of the row.
            for (int i = 0; i < 6; i++)
            {
                var zone = new GameObject("T3_TubeInspect_" + (i + 1));
                zone.layer = InteriorLayer;
                zone.transform.SetParent(tubes, false);
                BoxCollider col = zone.AddComponent<BoxCollider>();
                col.center = new Vector3(0.118f - 0.0472f * i, -0.055f, 0.342f);
                col.size = new Vector3(0.045f, 0.066f, 0.100f);
                col.enabled = false;
                colliderMap[col] = T3ControlKind.TubeI + i;
                controlColliders.Add(col);
            }
        }

        private void RegisterColliderNode(Transform t)
        {
            BoxCollider bc = t.GetComponent<BoxCollider>();
            if (bc == null && t.name == "Handle_Side_Left_Body_Surface")
                bc = AddFallbackBoxCollider(t);
            if (bc == null)
                return;

            T3ControlKind kind = ResolveAncestorKind(t);
            if (kind == T3ControlKind.None)
                return;

            Vector3 raw = bc.size;
            float padX, padY, padZ;
            T3PLLa38ControlMath.PadControlColliderSize(kind, raw.x, raw.y, raw.z, out padX, out padY, out padZ);
            bc.size = new Vector3(padX, padY, padZ);
            colliderMap[bc] = kind;
            controlColliders.Add(bc);
            if (t.parent?.name == "Lid_Front")
                lidCollider = bc;
        }

        private static T3ControlKind ResolveAncestorKind(Transform t)
        {
            Transform cur = t.parent != null ? t.parent : t;
            for (int depth = 0; depth < 3 && cur != null; depth++)
            {
                T3ControlKind kind = T3PLLa38ControlMath.ClassifyControlNode(cur.name);
                if (kind != T3ControlKind.None)
                    return kind;
                cur = cur.parent;
            }
            return T3ControlKind.None;
        }

        private static BoxCollider AddFallbackBoxCollider(Transform t)
        {
            MeshFilter mf = t.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null)
                return null;

            BoxCollider bc = t.gameObject.AddComponent<BoxCollider>();
            bc.center = mf.sharedMesh.bounds.center;
            bc.size = Vector3.Max(mf.sharedMesh.bounds.size, Vector3.one * 0.015f);
            bc.enabled = false;
            return bc;
        }

        private void ApplyLidVisibility()
        {
            for (int i = 0; i < lidRenderers.Count; i++)
            {
                if (lidRenderers[i] != null)
                    lidRenderers[i].enabled = lidAttached;
            }
            ApplyColliderStates();
        }

        private void CloneEmissiveMaterials()
        {
            MeshRenderer[] mrs = GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < mrs.Length; i++)
            {
                MeshRenderer mr = mrs[i];
                if (mr.name == "Chassis_Assembly_Tubes_Filament")
                    combinedTubeFilamentRenderer = mr;
                else if (mr.name == "Chassis_Assembly_Tubes_TubeGlass")
                    combinedTubeGlassRenderer = mr;
                else if (mr.name == "Chassis_Assembly_Tubes_Surface")
                    combinedTubeSurfaceRenderer = mr;

                Material[] mats = mr.sharedMaterials;
                if (mats == null)
                    continue;

                if (ReplaceEmissiveSlotMaterials(mats))
                    mr.sharedMaterials = mats;
            }
        }

        private bool ReplaceEmissiveSlotMaterials(Material[] mats)
        {
            bool changed = false;
            for (int j = 0; j < mats.Length; j++)
            {
                Material m = mats[j];
                if (m == null)
                    continue;
                if (m.name.StartsWith("T3_Dial", StringComparison.Ordinal))
                {
                    if (dialMat == null) dialMat = new Material(m);
                    mats[j] = dialMat;
                    changed = true;
                }
                else if (m.name.StartsWith("T3_VoltmeterFace", StringComparison.Ordinal))
                {
                    if (voltmeterMat == null) voltmeterMat = new Material(m);
                    mats[j] = voltmeterMat;
                    changed = true;
                }
                else if (m.name.StartsWith("T3_Filament", StringComparison.Ordinal))
                {
                    if (filamentMat == null) filamentMat = new Material(m);
                    mats[j] = filamentMat;
                    changed = true;
                }
                else if (m.name.StartsWith("T3_TubeGlass", StringComparison.Ordinal) && tubeGlassTemplateMat == null)
                {
                    tubeGlassTemplateMat = m;
                }
            }
            return changed;
        }

        private void BuildTubeVisuals(Shader stubCutoutShader)
        {
            Transform chassisRoot;
            if (!nodes.TryGetValue("Chassis_Assembly", out chassisRoot) || chassisRoot == null)
                return;

            bool cutStaticTubes = tubeSurfaceCutout.TryAttach(
                combinedTubeSurfaceRenderer, stubCutoutShader, ownedTubeMaterials);
            tubeSlotVisualsBuilt = T3TubeVisualBuilder.TryBuild(
                chassisRoot,
                tubeGlassTemplateMat,
                filamentMat,
                cutStaticTubes,
                tubeSlotVisuals,
                ownedTubeMeshes,
                ownedTubeMaterials);
            if (!tubeSlotVisualsBuilt)
                return;

            if (combinedTubeFilamentRenderer != null)
                combinedTubeFilamentRenderer.enabled = false;
            if (combinedTubeGlassRenderer != null)
                combinedTubeGlassRenderer.enabled = false;
            tubeAnimator.Initialize(chassisRoot, tubeGlassTemplateMat, ownedTubeMeshes, ownedTubeMaterials);
            playTubeSeatClickAction = PlayTubeSeatClick;

            Vector3 worldTip = chassisRoot.TransformPoint(new Vector3(0.1f, 0f, 0f));
            Vector3 inRig = transform.InverseTransformPoint(worldTip);
            tubeSlotsRightOnPositiveX = inRig.x >= 0f;
        }

        private static void DestroyOwnedObjects<T>(List<T> items) where T : Object
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] != null)
                    Destroy(items[i]);
            }
            items.Clear();
        }

        private void ConfigureLightingAndProbes(Transform radioRoom)
        {
            LightProbeProxyVolume roomLppv = radioRoom.GetComponentInChildren<LightProbeProxyVolume>(true);
            MeshRenderer[] mrs = GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < mrs.Length; i++)
            {
                MeshRenderer mr = mrs[i];
                mr.receiveShadows = true;
                if (mr.shadowCastingMode != ShadowCastingMode.Off)
                    mr.shadowCastingMode = ShadowCastingMode.On;
                if (roomLppv != null)
                {
                    mr.lightProbeUsage = LightProbeUsage.UseProxyVolume;
                    mr.lightProbeProxyVolumeOverride = roomLppv.gameObject;
                }
            }

            float frontSignZ = -1f;
            Transform doorNode;
            if (nodes.TryGetValue("Door_Tubes", out doorNode) && doorNode != null)
            {
                Vector3 inRig = transform.InverseTransformPoint(doorNode.position);
                if (Mathf.Abs(inRig.z) > 0.01f)
                    frontSignZ = inRig.z >= 0f ? 1f : -1f;
            }

            dialLight = CreatePointLight("T3_DialBacklight", new Vector3(0f, 0.21f, frontSignZ * 0.115f), new Color(1.0f, 0.72f, 0.34f), 0.45f);
            tubeLightLeft = CreatePointLight("T3_TubeGlow_L", new Vector3(-0.072f, 0.340f, frontSignZ * 0.068f), new Color(1.0f, 0.36f, 0.05f), 0.28f);
            tubeLightRight = CreatePointLight("T3_TubeGlow_R", new Vector3(0.072f, 0.340f, frontSignZ * 0.068f), new Color(1.0f, 0.36f, 0.05f), 0.28f);
        }

        private void BuildPostErdeInteractive()
        {
            postErdeFrontSignZ = ResolveFrontSignZ();
            Vector3 anchorLocal = ComputePostErdeLocalPos(postErdeFrontSignZ);

            GameObject go = new GameObject("T3_Post_Erde_Interactive");
            go.layer = InteriorLayer;
            go.transform.SetParent(transform, false);
            go.transform.localPosition = anchorLocal;
            go.transform.localRotation = Quaternion.identity;

            BoxCollider col = go.AddComponent<BoxCollider>();
            float px, py, pz;
            T3PLLa38ControlMath.PadControlColliderSize(T3ControlKind.GroundPost, 0.014f, 0.014f, 0.014f, out px, out py, out pz);
            col.size = new Vector3(px, py, pz);
            col.enabled = false;
            colliderMap[col] = T3ControlKind.GroundPost;
            controlColliders.Add(col);

            CreatePostErdePrimitives(go.transform);
            UpdatePostErdeVisual();
        }

        private float ResolveFrontSignZ()
        {
            Transform doorNode;
            if (nodes.TryGetValue("Door_Tubes", out doorNode) && doorNode != null)
            {
                Vector3 inRig = transform.InverseTransformPoint(doorNode.position);
                if (Mathf.Abs(inRig.z) > 0.01f)
                    return inRig.z >= 0f ? 1f : -1f;
            }
            return -1f;
        }

        private Vector3 ComputePostErdeLocalPos(float frontSignZ)
        {
            Transform bandNode;
            Transform volNode;
            if (nodes.TryGetValue("Ctrl_Band_Selector", out bandNode) && bandNode != null)
            {
                Vector3 bandLocal = transform.InverseTransformPoint(bandNode.position);
                float rightSign = 1f;
                if (nodes.TryGetValue("Ctrl_Lautstaerke", out volNode) && volNode != null)
                {
                    Vector3 volLocal = transform.InverseTransformPoint(volNode.position);
                    rightSign = volLocal.x >= bandLocal.x ? 1f : -1f;
                }
                return new Vector3(
                    bandLocal.x + rightSign * (-0.0075f),
                    bandLocal.y - 0.0595f,
                    bandLocal.z + frontSignZ * 0.0155f);
            }
            return new Vector3(-0.123f, 0.037f, frontSignZ * 0.104f);
        }

        private void CreatePostErdePrimitives(Transform parent)
        {
            erdeStudMat = CreateUnlitOrStandardMaterial(new Color(0.76f, 0.78f, 0.80f), 0.75f, 0.35f);
            erdeNutMat = CreateUnlitOrStandardMaterial(new Color(0.08f, 0.085f, 0.095f), 0.1f, 0.55f);
            erdeLugMat = CreateUnlitOrStandardMaterial(new Color(0.72f, 0.58f, 0.24f), 0.85f, 0.35f);

            postErdeStudVisual = CreatePrimitivePart("Post_Erde_Stud", PrimitiveType.Cylinder, parent, erdeStudMat);
            postErdeStudVisual.localPosition = new Vector3(0f, 0f, -postErdeFrontSignZ * 0.001f);
            postErdeStudVisual.localRotation = Quaternion.Euler(90f, 0f, 0f);
            postErdeStudVisual.localScale = new Vector3(0.0068f, 0.0040f, 0.0068f);

            postErdeNutVisual = CreatePrimitivePart("Post_Erde_KnurledCap", PrimitiveType.Cylinder, parent, erdeNutMat);
            postErdeNutTightLocalPos = Vector3.zero;
            postErdeNutVisual.localPosition = postErdeNutTightLocalPos;
            postErdeNutVisual.localRotation = Quaternion.Euler(90f, 0f, 0f);
            postErdeNutVisual.localScale = new Vector3(0.0108f, 0.0022f, 0.0108f);

            postErdeLugVisual = CreatePrimitivePart("Post_Erde_SpadeLug", PrimitiveType.Cube, parent, erdeLugMat);
            postErdeLugVisual.localPosition = new Vector3(0f, -0.006f, -postErdeFrontSignZ * 0.0022f);
            postErdeLugVisual.localRotation = Quaternion.identity;
            postErdeLugVisual.localScale = new Vector3(0.0048f, 0.010f, 0.0012f);
        }

        private static Transform CreatePrimitivePart(string partName, PrimitiveType type, Transform parent, Material mat)
        {
            GameObject part = GameObject.CreatePrimitive(type);
            part.name = partName;
            part.layer = InteriorLayer;
            Collider primCol = part.GetComponent<Collider>();
            if (primCol != null)
                Destroy(primCol);
            Renderer r = part.GetComponent<Renderer>();
            if (r != null && mat != null)
                r.sharedMaterial = mat;
            part.transform.SetParent(parent, false);
            return part.transform;
        }

        private static Material CreateUnlitOrStandardMaterial(Color albedo, float metallic, float smoothness)
        {
            Shader sh = FunkpeilCompassRig.ResolveStandardDwsShader();
            Material mat = sh != null ? new Material(sh) : null;
            if (mat != null)
            {
                mat.color = albedo;
                mat.SetFloat("_Metallic", metallic);
                mat.SetFloat("_Glossiness", smoothness);
                FunkpeilCompassRig.ApplyDwsDefaults(mat);
            }
            return mat;
        }

        private static void DestroyMaterial(ref Material mat)
        {
            if (mat != null)
            {
                Destroy(mat);
                mat = null;
            }
        }

        private void UpdatePostErdeVisual()
        {
            if (postErdeStudVisual != null)
                postErdeStudVisual.gameObject.SetActive(!groundConnected);

            if (postErdeNutVisual != null)
            {
                postErdeNutVisual.localPosition = groundConnected
                    ? postErdeNutTightLocalPos
                    : postErdeNutTightLocalPos + new Vector3(0f, 0f, postErdeFrontSignZ * 0.006f);
                postErdeNutVisual.localRotation = Quaternion.Euler(90f, 0f, 0f)
                    * Quaternion.Euler(0f, groundConnected ? 0f : 120f, 0f);
            }

            if (postErdeLugVisual != null)
            {
                postErdeLugVisual.localRotation = Quaternion.Euler(groundConnected ? 0f : 14f, 0f, groundConnected ? 0f : -18f);
            }
        }

        private Light CreatePointLight(string objName, Vector3 localPos, Color color, float range)
        {
            GameObject lightGo = new GameObject(objName);
            lightGo.layer = InteriorLayer;
            lightGo.transform.SetParent(transform, false);
            lightGo.transform.localPosition = localPos;
            Light l = lightGo.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.range = range;
            l.intensity = 0f;
            l.shadows = LightShadows.None;
            l.cullingMask = 1 << InteriorLayer;
            return l;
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

        private static PlayerShip ResolveCurrentPlayerShip()
        {
            InjectionFramework framework = InjectionFramework.Instance;
            if (framework == null)
                return null;

            IPlayerShipProxy proxy = framework.GetInstance<IPlayerShipProxy>();
            return proxy != null ? proxy.CurrentShip : framework.GetInstance<PlayerShip>();
        }

        private static bool IsReplacementPart(Cargo cargo)
        {
            if (cargo == null)
                return false;
            return string.Equals(cargo.name, "Replacement Parts", StringComparison.Ordinal)
                || string.Equals(cargo.Name, "Replacement Parts", StringComparison.Ordinal);
        }

        private static bool HasShipReplacementPart(PlayerShip ship)
        {
            if (ship == null || ship.MainStorage == null)
                return false;

            Storage storage = ship.MainStorage;
            float total = 0f;
            for (int i = storage.SlotCount - 1; i >= 0; i--)
            {
                if (storage.GetItemAt(i) is Cargo cargo && IsReplacementPart(cargo))
                {
                    total += cargo.Count;
                    if (total >= 1f)
                        return true;
                }
            }
            return false;
        }

        private static bool TryConsumeShipReplacementPart(PlayerShip ship)
        {
            if (!HasShipReplacementPart(ship))
                return false;

            Storage storage = ship.MainStorage;
            float remaining = 1f;
            for (int i = storage.SlotCount - 1; i >= 0 && remaining > 0f; i--)
            {
                if (!(storage.GetItemAt(i) is Cargo cargo) || !IsReplacementPart(cargo) || cargo.Count <= 0f)
                    continue;
                float take = Math.Min(cargo.Count, remaining);
                cargo.Consume(take);
                remaining -= take;
            }
            return remaining <= 0.001f;
        }

        private void StepShipAndBatteries()
        {
            Sandbox currentSandbox = Sandbox.Instance;
            if (currentSandbox == null)
            {
                lastSandboxInstance = null;
                sampledShip = null;
                cachedInteriorLighting = null;
                hasLastGameTime = false;
                exteriorAntenna.Reset();
                SampleDockAndDieselState(null);
                return;
            }

            if (!ReferenceEquals(currentSandbox, lastSandboxInstance))
            {
                lastSandboxInstance = currentSandbox;
                sampledShip = null;
                cachedInteriorLighting = null;
                hasLastGameTime = false;
                SampleDockAndDieselState(null);
                shipPollTimer = 0f;
            }

            shipPollTimer -= Time.unscaledDeltaTime;
            if (shipPollTimer <= 0f)
            {
                shipPollTimer = 0.5f;
                SampleShipState();
            }

            DateTime nowUtc = GameTimeResolver.GetUtcNow();
            float dtHours = T3PLLa38ElectricsMath.ComputeElapsedGameHours(lastGameTimeUtc, nowUtc, hasLastGameTime);
            lastGameTimeUtc = nowUtc;
            hasLastGameTime = true;

            if (dtHours > 0f)
            {
                bool activePower = powerOn && !equipmentOutage;
                T3PLLa38ElectricsMath.StepBatteries(
                    dtHours, activePower, cachedInPortDocked, cachedDieselsRunning,
                    ref heaterBattery01, ref anodeBattery01);

                bool wetOrFlooded = cachedCompartment.IsNotNull() && cachedCompartment.WaterElevationAboveFloor > 0.05f;
                bool fireOrEvac = cachedCompartment.IsNotNull() && cachedCompartment.Evacuation;
                T3PLLa38ElectricsMath.StepScreenGridHumidity(
                    dtHours, wetOrFlooded, fireOrEvac, activePower, cachedInPortDocked, ref screenGridHealth01);

                int wearSlot = UnityEngine.Random.Range(0, 6);
                int beforeWear = tubeConditions;
                if (T3PLLa38ElectricsMath.StepTubeThermalWear(
                        dtHours, activePower, hTrimmerDeg, heaterBattery01,
                        ref tubeOverheatHours, ref tubeConditions, wearSlot))
                {
                    TriggerFaultAnimations(beforeWear, tubeConditions, activePower && warmup01 > 0.1f);
                    UpdateVoltmeterNeedle();
                    UpdateLighting();
                    audioFx?.Play(T3MechanicalSoundKind.TubeBurnout);
                }
            }
        }

        private void SampleShipState()
        {
            PlayerShip ship = ResolveCurrentPlayerShip();
            sampledShip = ship;
            if (ship == null)
            {
                UnsubscribeDamageEvents();
                exteriorAntenna.Reset();
                SampleDockAndDieselState(null);
                equipmentOutage = false;
                return;
            }

            SubscribeDamageEvents(ship);
            exteriorAntenna.Sync(ship, loopRelativeDeg);

            if (!cachedInteriorLighting.IsNotNull())
                cachedInteriorLighting = ResolveInteriorLighting(ship);

            SampleDockAndDieselState(ship);
            UpdateEquipmentOutage(ship);
        }

        private void SubscribeDamageEvents(PlayerShip ship)
        {
            if (!ReferenceEquals(subscribedShip, ship))
            {
                UnsubscribeDamageEvents();
                subscribedShip = ship;
                ship.Damaged += OnShipDamaged;
            }

            PlayerShipRadio radio = ship.Radio;
            if (!ReferenceEquals(subscribedRadio, radio))
            {
                if (subscribedRadio != null)
                    subscribedRadio.Damaged -= OnRadioEquipmentDamaged;
                subscribedRadio = radio;
                if (subscribedRadio != null)
                {
                    subscribedRadio.Damaged += OnRadioEquipmentDamaged;
                    if (!cachedCompartment.IsNotNull())
                        cachedCompartment = subscribedRadio.GetComponentInParent<Compartment>();
                }
            }

            if (!ReferenceEquals(subscribedCompartment, cachedCompartment))
            {
                if (subscribedCompartment != null)
                    subscribedCompartment.EvacuationChanged -= OnCompartmentEvacuationChanged;
                subscribedCompartment = cachedCompartment;
                if (subscribedCompartment != null)
                    subscribedCompartment.EvacuationChanged += OnCompartmentEvacuationChanged;
            }
        }

        private void UnsubscribeDamageEvents()
        {
            if (subscribedShip != null)
            {
                subscribedShip.Damaged -= OnShipDamaged;
                subscribedShip = null;
            }
            if (subscribedRadio != null)
            {
                subscribedRadio.Damaged -= OnRadioEquipmentDamaged;
                subscribedRadio = null;
            }
            if (subscribedCompartment != null)
            {
                subscribedCompartment.EvacuationChanged -= OnCompartmentEvacuationChanged;
                subscribedCompartment = null;
            }
        }

        private void OnCompartmentEvacuationChanged(Compartment compartment)
        {
            UpdateEquipmentOutage(sampledShip);
            SyncElectricsToBus();
            UpdateVoltmeterNeedle();
            UpdateLighting();
        }

        private void OnShipDamaged(DamageEvent e)
        {
            if (e == null || e.DamageType == DamageType.Collision || e.Radius <= 12.5f || e.Damage <= 0f)
                return;
            if (Time.unscaledTime - lastShockTime < 1.5f)
                return;
            lastShockTime = Time.unscaledTime;

            float severity = Mathf.Clamp(e.Damage * 0.02f, 0.14f, 0.65f);
            ApplyShockFault(severity);
        }

        private void OnRadioEquipmentDamaged(EquipmentDamageEvent e)
        {
            if (e.Damage <= 0f)
                return;
            if (Time.unscaledTime - lastShockTime < 0.75f)
                return;
            lastShockTime = Time.unscaledTime;

            float severity = Mathf.Clamp01(e.Damage);
            ApplyShockFault(severity);
        }

        private void ApplyShockFault(float severity)
        {
            int nextTubes;
            bool nextGround;
            T3PLLa38ElectricsMath.EvaluateShockDamage(
                severity, tubeConditions, groundConnected, UnityEngine.Random.Range(0, 6),
                out nextTubes, out nextGround);
            if (nextTubes == tubeConditions && nextGround == groundConnected)
                return;

            int beforeTubes = tubeConditions;
            bool tubeDamaged = nextTubes != tubeConditions;
            bool newlyBroken = HasNewlyBrokenTube(tubeConditions, nextTubes);
            tubeConditions = nextTubes;
            groundConnected = nextGround;
            TriggerFaultAnimations(beforeTubes, tubeConditions, powerOn && !equipmentOutage && warmup01 > 0.1f);
            UpdatePostErdeVisual();
            SyncElectricsToBus();
            UpdateVoltmeterNeedle();
            UpdateLighting();
            if (newlyBroken)
                audioFx?.Play(T3MechanicalSoundKind.TubeShatter);
            else if (tubeDamaged)
                audioFx?.Play(T3MechanicalSoundKind.TubeBurnout);
        }

        private void TriggerFaultAnimations(int before, int after, bool wasPowered)
        {
            for (int i = 0; i < 6; i++)
            {
                T3TubeCondition prev = T3PLLa38ControlMath.GetTubeCondition(before, i);
                T3TubeCondition next = T3PLLa38ControlMath.GetTubeCondition(after, i);
                if (prev == next)
                    continue;
                if (next == T3TubeCondition.Broken)
                    tubeAnimator.TriggerShatter(i, wasPowered);
                else if (next == T3TubeCondition.BurnedOut)
                    tubeAnimator.TriggerBurnout(i, wasPowered);
            }
        }

        private static bool HasNewlyBrokenTube(int before, int after)
        {
            for (int i = 0; i < 6; i++)
            {
                if (T3PLLa38ControlMath.GetTubeCondition(before, i) != T3TubeCondition.Broken
                    && T3PLLa38ControlMath.GetTubeCondition(after, i) == T3TubeCondition.Broken)
                {
                    return true;
                }
            }
            return false;
        }

        private void UpdateEquipmentOutage(PlayerShip ship)
        {
            outageFlooded = cachedCompartment.IsNotNull() && cachedCompartment.WaterElevationAboveFloor >= 0.35f;
            outageRadioDamaged = subscribedRadio.IsNotNull() && subscribedRadio.HasDisableFlag(DeviceDisableFlag.Damage);
            outageFireOrEvac = cachedCompartment.IsNotNull() && cachedCompartment.Evacuation && ship != null && !cachedInPortDocked;
            equipmentOutage = outageFlooded || outageRadioDamaged || outageFireOrEvac;
        }

        private void SampleDockAndDieselState(PlayerShip ship)
        {
            if (ship == null)
            {
                T3PLLa38ElectricsMath.ResolveDockAndDieselFlags(
                    false, false, false, false, false, 0, false,
                    out cachedInPortDocked, out cachedDieselsRunning);
                return;
            }

            PlayerShipEngine diesel = ship.DieselEngine;
            bool hasDiesel = diesel != null;
            T3PLLa38ElectricsMath.ResolveDockAndDieselFlags(
                true,
                ship.Docked,
                hasDiesel,
                hasDiesel && ship.ActiveEngine == diesel,
                hasDiesel && diesel.enabled,
                hasDiesel ? diesel.GearIndex : 0,
                hasDiesel && diesel.LoadBatteryStationary,
                out cachedInPortDocked,
                out cachedDieselsRunning);
        }

        private static PlayerShipInteriorLighting ResolveInteriorLighting(PlayerShip ship)
        {
            InjectionFramework framework = InjectionFramework.Instance;
            PlayerShipInteriorLighting lighting = framework?.GetInstance<PlayerShipInteriorLighting>();
            if (lighting.IsNotNull())
                return lighting;
            if (!ship.IsNotNull() || !ship.Interior.IsNotNull())
                return null;
            return ship.Interior.GetComponent<PlayerShipInteriorLighting>();
        }

        private void SyncElectricsToBus()
        {
            bool activePower = powerOn && !equipmentOutage;
            float tubeGain = T3PLLa38ElectricsMath.ComputeEffectiveTubeAudioGain(
                activePower, warmup01, hTrimmerDeg, heaterBattery01, anodeBattery01,
                screenGridHealth01, tubeConditions, equipmentOutage);
            T3PowerNoiseProfile noise = T3PLLa38ElectricsMath.ComputePowerNoise(
                activePower, warmup01, hTrimmerDeg, heaterBattery01,
                groundConnected, cachedInPortDocked, cachedDieselsRunning, bandIndex);

            float extraBrush, extraOverheat;
            T3PLLa38ElectricsMath.ComputeFaultNoiseLevels(
                activePower, warmup01, screenGridHealth01, tubeConditions, equipmentOutage,
                out extraBrush, out extraOverheat);

            RadioPowerBus.TryPublishOwnerState(
                this,
                activePower,
                groundConnected,
                tubeGain,
                noise.Hum50HzLevel,
                noise.UmformerLevel,
                noise.BrushNoiseLevel + extraBrush,
                noise.OverheatNoiseLevel + extraOverheat,
                heaterBattery01,
                anodeBattery01);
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

        private void ApplyAllTransformsImmediate()
        {
            ApplyBlenderZ("Ctrl_Power_Aus_Ein", T3PLLa38ControlMath.ComputePowerSwitchBlenderDeg(powerOn));
            ApplyBandTransform();
            ApplyDialTransform();
            ApplyBlenderY("Ctrl_Lautstaerke", volumeDeg);
            ApplyBlenderY("Ctrl_Rueckkopplung", feedbackDeg);
            ApplyBlenderY("Ctrl_Regler_Peilen", reglerPeilenDeg);
            ApplyBlenderY("Ctrl_Regler_Seite", reglerSeiteDeg);
            ApplyBlenderY("Ctrl_Seite_Peilen", T3PLLa38ControlMath.ComputeSeitePeilenBlenderDeg(seiteMode));
            ApplyBlenderZ("Ctrl_Rund_Empfang", T3PLLa38ControlMath.ComputeRundSwitchBlenderDeg(rundEmpfangOn));
            ApplyBlenderY("Ctrl_H_Trimmer", hTrimmerDeg);
            ApplyBlenderY("Ctrl_Batterie_Rohren", T3PLLa38ControlMath.BattTestAnglesBlenderDeg[battTestIndex]);
            ApplyBlenderZ("Ctrl_Crank_Handle", crankHandleCurrentDeg);
            lidCurrentDeg = lidOpen ? 162f : 0f;
            doorCurrentDeg = doorTubesOpen ? 95f : 0f;
            capCurrentDeg = capBatteryOpen ? 105f : 0f;
            coverCurrentDeg = coverAntennaOpen ? 90f : 0f;
            ApplyDoorRotations();
            UpdateVoltmeterNeedle();
            UpdateLighting();
        }

        private void StepDoorHinges()
        {
            float dt = Time.unscaledDeltaTime * 280f;
            lidCurrentDeg = Mathf.MoveTowards(lidCurrentDeg, lidOpen ? 162f : 0f, dt);
            doorCurrentDeg = Mathf.MoveTowards(doorCurrentDeg, doorTubesOpen ? 95f : 0f, dt);
            capCurrentDeg = Mathf.MoveTowards(capCurrentDeg, capBatteryOpen ? 105f : 0f, dt);
            coverCurrentDeg = Mathf.MoveTowards(coverCurrentDeg, coverAntennaOpen ? 90f : 0f, dt);
            ApplyDoorRotations();
        }

        private void ApplyDoorRotations()
        {
            ApplyBlenderZ("Lid_Front", -lidCurrentDeg);
            ApplyBlenderX("Door_Tubes", doorCurrentDeg);
            ApplyBlenderZ("Cap_Battery", capCurrentDeg);
            ApplyBlenderX("Cover_Top_Antenna", T3PLLa38ControlMath.ComputeTopAntennaCoverBlenderDeg(coverCurrentDeg));
        }

        private void ApplyBandTransform()
        {
            ApplyBlenderY("Ctrl_Band_Selector", T3PLLa38ControlMath.BandIndexToBlenderAngle(bandIndex));
            Transform slider;
            if (nodes.TryGetValue("Ctrl_Cursor_Band_Slider", out slider) && slider != null)
            {
                Vector3 lp = slider.localPosition;
                lp.z = T3PLLa38ControlMath.BandIndexToSliderLocalZ(bandIndex);
                slider.localPosition = lp;
            }
        }

        private void ApplyDialTransform()
        {
            ApplyBlenderY("Ctrl_Dial_Cursor", dialBlenderDeg);
            ApplyBlenderY("Ctrl_Tuning_Crank", dialBlenderDeg * T3PLLa38ControlMath.TuningCrankGearRatio);
        }

        private void UpdateVoltmeterNeedle()
        {
            bool activePower = powerOn && !equipmentOutage;
            int tube = battTestIndex - 3;
            float tubeHealth = tube >= 0 && tube < 6
                && T3PLLa38ControlMath.GetTubeCondition(tubeConditions, tube) != T3TubeCondition.Working ? 0f : 1f;
            float needleDeg = T3PLLa38ElectricsMath.ComputeVoltmeterNeedleBlenderDeg(
                activePower, battTestIndex, hTrimmerDeg, warmup01, heaterBattery01, anodeBattery01, screenGridHealth01, tubeHealth);
            ApplyBlenderY("Needle_Voltmeter", needleDeg * warmup01 + (-50.5f) * (1f - warmup01));
        }

        private void StepCrankHandle()
        {
            bool moved = crankMovedThisFrame;
            crankMovedThisFrame = false;
            T3PLLa38ControlMath.StepCrankHandle(
                Time.unscaledDeltaTime, collidersActive, moved,
                ref crankIdleTimerSec, ref crankHandleCurrentDeg);
            ApplyBlenderZ("Ctrl_Crank_Handle", crankHandleCurrentDeg);
        }

        private void StepInteriorLightingAdapt()
        {
            float targetRed = 0f;
            float targetBlue = 0f;
            if (cachedInteriorLighting.IsNotNull())
            {
                float[] presets = cachedInteriorLighting.Presets;
                if (presets?.Length >= 3)
                {
                    targetRed = presets[1];
                    targetBlue = presets[2];
                }
                else
                {
                    PlayerShipInteriorLighting.LightSet dom = cachedInteriorLighting.DominantPreset;
                    targetRed = dom == PlayerShipInteriorLighting.LightSet.Red ? 1f : 0f;
                    targetBlue = dom == PlayerShipInteriorLighting.LightSet.Blue ? 1f : 0f;
                }
            }

            float step = 2.2f * Time.unscaledDeltaTime;
            currentRedLight01 = Mathf.MoveTowards(currentRedLight01, targetRed, step);
            currentBlueLight01 = Mathf.MoveTowards(currentBlueLight01, targetBlue, step);
        }

        private void PlayTubeSeatClick()
        {
            audioFx?.Play(T3MechanicalSoundKind.RotaryDetent);
        }

        private void UpdateLighting()
        {
            UpdateLighting(0f);
        }

        private void UpdateLighting(float animDt)
        {
            bool activePower = powerOn && !equipmentOutage;
            T3LightingState ls = T3PLLa38ControlMath.ComputeLighting(
                activePower, warmup01, hTrimmerDeg, currentRedLight01, currentBlueLight01);

            Color dialTint = new Color(ls.DialColorR, ls.DialColorG, ls.DialColorB);
            Color voltTint = new Color(ls.VoltmeterColorR, ls.VoltmeterColorG, ls.VoltmeterColorB);
            Color pointTint = new Color(ls.PointLightColorR, ls.PointLightColorG, ls.PointLightColorB);
            float lidLightFactor = T3PLLa38ControlMath.ComputeFrontLidLightFactor(lidAttached, lidCurrentDeg);
            float frontMask = 0.15f + 0.85f * lidLightFactor;

            dialMat?.SetColor(EmissionColorId, dialTint * (ls.DialEmission * frontMask));
            voltmeterMat?.SetColor(EmissionColorId, voltTint * (ls.VoltmeterEmission * frontMask));
            Color litFilament = new Color(1.0f, 0.36f, 0.05f) * ls.FilamentEmission;
            if (tubeSlotVisualsBuilt)
            {
                tubeAnimator.StepAndApply(
                    animDt, doorCurrentDeg > 25f, tubeConditions, litFilament, tubeSlotVisuals, playTubeSeatClickAction);
            }
            else
            {
                filamentMat?.SetColor(EmissionColorId, litFilament);
            }

            if (dialLight != null)
            {
                dialLight.color = pointTint;
                dialLight.intensity = ls.PointLightIntensity * lidLightFactor;
            }
            compassRig?.SetBacklight(ls.DialEmission, ls.PointLightIntensity * 0.45f, dialTint);

            float doorFactor = T3PLLa38ControlMath.ComputeTubeDoorLightFactor(doorCurrentDeg);
            float tubeInt = ls.TubeLightIntensity * (0.04f + 0.96f * doorFactor);
            float lowFactor = T3PLLa38ElectricsMath.ComputeTubeGroupLightFactor(tubeConditions, 0, 3);
            float highFactor = T3PLLa38ElectricsMath.ComputeTubeGroupLightFactor(tubeConditions, 3, 3);
            if (tubeLightLeft != null)
                tubeLightLeft.intensity = tubeInt * (tubeSlotsRightOnPositiveX ? highFactor : lowFactor);
            if (tubeLightRight != null)
                tubeLightRight.intensity = tubeInt * (tubeSlotsRightOnPositiveX ? lowFactor : highFactor);
        }

        private void ApplyBlenderX(string nodeName, float deg)
        {
            Transform t;
            if (nodes.TryGetValue(nodeName, out t) && t != null)
                t.localRotation = Quaternion.Euler(deg, 0f, 0f);
        }

        private void ApplyBlenderY(string nodeName, float deg)
        {
            Transform t;
            if (nodes.TryGetValue(nodeName, out t) && t != null)
                t.localRotation = Quaternion.Euler(0f, -deg, 0f);
        }

        private void ApplyBlenderZ(string nodeName, float deg)
        {
            Transform t;
            if (nodes.TryGetValue(nodeName, out t) && t != null)
                t.localRotation = Quaternion.Euler(0f, 0f, -deg);
        }

        private static void SetLayerRecursive(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            for (int i = 0; i < root.childCount; i++)
                SetLayerRecursive(root.GetChild(i), layer);
        }
    }
}
