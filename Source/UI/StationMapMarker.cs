using System;
using DWS.Common.InjectionFramework;
using DWS.Common.Resources;
using UBOAT.Game.Core.Data;
using UBOAT.Game.Sandbox;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Own map markers for the radio stations (BeaconData) — a thin subclass
    /// of the shared <see cref="NavMapMarkerBase"/> skeleton (the lighthouse
    /// marker uses the same base). One marker per station: IconSonne icon,
    /// hover shows the name, click pins the multi-line tooltip with
    /// callsign, frequency, country and role (StationTooltipText).
    ///
    /// Stations are static lat/lon data with no sandbox entity, so unlike
    /// the lighthouse there is no save/load handling and no stale-marker
    /// maintenance: positions recompute every frame through
    /// EncounterToSceneSpace (the sandbox origin shifts between sessions).
    /// </summary>
    public sealed class StationMapMarker : NavMapMarkerBase
    {
        private const string IconPrefabName = "IconSonne";
        private const string IconSpriteFallback = "sone";
        private static readonly Color BroadcastIconColor = new Color(0.05f, 0.05f, 0.06f, 1f);
        private static readonly Color BroadcastBackdropColor = new Color(0.86f, 0.81f, 0.71f, 0.78f);
        private static readonly Color OutOfRangeBroadcastIconColor = new Color(0.08f, 0.08f, 0.09f, 0.42f);
        private static readonly Color OutOfRangeBroadcastBackdropColor = new Color(0.82f, 0.77f, 0.68f, 0.34f);
        private static readonly Color NavalCwIconColor = new Color(0.08f, 0.25f, 0.46f, 1f);
        private static readonly Color NavalCwBackdropColor = new Color(0.80f, 0.86f, 0.91f, 0.82f);
        private static readonly Color OutOfRangeNavalCwIconColor = new Color(0.14f, 0.28f, 0.44f, 0.42f);
        private static readonly Color OutOfRangeNavalCwBackdropColor = new Color(0.76f, 0.81f, 0.86f, 0.34f);
        private static readonly Color SonneMaintenanceIconColor = new Color(1f, 1f, 1f, 0.42f);
        private static readonly Color SonneMaintenanceBackdropColor = new Color(0.10f, 0.12f, 0.14f, 0.34f);
        private Texture2D broadcastIconTexture;
        private Sprite broadcastIconSprite;
        private Texture2D navalCwIconTexture;
        private Sprite navalCwIconSprite;

        protected override int MarkerCount => BeaconData.Stations.Length;

        /// <summary>Radio stations are static during a session; match the
        /// lighthouse 10 s reconcile cadence instead of scanning every second.</summary>
        protected override float ReconcileIntervalSeconds => 10f;

        protected override string PointKey(int index)
        {
            return MapMarkerPoints.StationKey(
                index < BeaconData.Stations.Length ? BeaconData.Stations[index].Name : null);
        }

        protected override MapMarkerKind PointKind(int index)
        {
            return MapMarkerKind.Station;
        }

        /// <summary>Stale cleanup scope: only station keys may be destroyed by
        /// this component's reconcile (never lighthouse/fix keys).</summary>
        protected override bool OwnsKey(string key)
        {
            return !string.IsNullOrEmpty(key)
                && key.StartsWith(MapMarkerPoints.StationKeyPrefix, System.StringComparison.Ordinal);
        }

        protected override string HoverText(int index) => StationTooltipText.Hover(BeaconData.Stations[index]);

        protected override string PinnedText(int index)
        {
            BeaconStation station = BeaconData.Stations[index];
            string language = ResolveCurrentLanguage();
            StationManager manager = SonneController.Instance?.StationManager;
            if (manager == null || !manager.HasPosition)
                return StationTooltipText.Pinned(station, 0f, false, false, default(DateTime), language);

            float distKm = GeoMath.HaversineKm(
                manager.PlayerLatitude, manager.PlayerLongitude,
                (float)station.Latitude, (float)station.Longitude);
            return StationTooltipText.Pinned(station, distKm, true, manager.IsNight, manager.CampaignUtc, language);
        }

        private static string ResolveCurrentLanguage()
        {
            string language = ResolveGameLanguage();
            if (string.Equals(language, "Russian", StringComparison.OrdinalIgnoreCase)
                && !TooltipFontSupportsCyrillic())
            {
                return "English";
            }
            return language;
        }

        private static string ResolveGameLanguage()
        {
            InjectionFramework framework = InjectionFramework.Instance;
            ILocale loc = framework?.GetInstance<ILocale>();
            if (loc != null && !string.IsNullOrEmpty(loc.Language))
                return loc.Language;
            Locale concrete = framework?.GetInstance<Locale>();
            if (concrete != null && !string.IsNullOrEmpty(concrete.Language))
                return concrete.Language;
            return RadioLocale.GetCurrentLanguage();
        }

        protected override bool HasContent(int index) => true;

        protected override Vector2 GetEncounterPosition(int index) =>
            Coordinates.ToWorldPosition(
                (float)BeaconData.Stations[index].Latitude,
                (float)BeaconData.Stations[index].Longitude);

        protected override Sprite IconSprite(int index)
        {
            BeaconStationRole role = GetStationRole(index);
            if (role == BeaconStationRole.BroadcastRdf)
                return GetBroadcastIconSprite() ?? base.IconSprite(index);
            if (role == BeaconStationRole.NavalCwBeacon || role == BeaconStationRole.RadioBeaconOnly)
                return GetNavalCwIconSprite() ?? base.IconSprite(index);
            return base.IconSprite(index);
        }

        protected override Color IconColor(int index)
        {
            BeaconStationRole role = GetStationRole(index);
            if (role == BeaconStationRole.BroadcastRdf)
                return IsStationCurrentlyReachable(index) ? BroadcastIconColor : OutOfRangeBroadcastIconColor;
            if (role == BeaconStationRole.NavalCwBeacon || role == BeaconStationRole.RadioBeaconOnly)
                return IsStationCurrentlyReachable(index) ? NavalCwIconColor : OutOfRangeNavalCwIconColor;
            return IsSonneInMaintenance(index) ? SonneMaintenanceIconColor : Color.white;
        }

        protected override Color BackdropColor(int index)
        {
            BeaconStationRole role = GetStationRole(index);
            if (role == BeaconStationRole.BroadcastRdf)
                return IsStationCurrentlyReachable(index) ? BroadcastBackdropColor : OutOfRangeBroadcastBackdropColor;
            if (role == BeaconStationRole.NavalCwBeacon || role == BeaconStationRole.RadioBeaconOnly)
                return IsStationCurrentlyReachable(index) ? NavalCwBackdropColor : OutOfRangeNavalCwBackdropColor;
            return IsSonneInMaintenance(index) ? SonneMaintenanceBackdropColor : MapMarkerPointBridge.DefaultBackdropColor;
        }

        private static bool IsSonneInMaintenance(int index)
        {
            StationManager manager = SonneController.Instance?.StationManager;
            if (manager == null || index < 0 || index >= BeaconData.Stations.Length)
                return false;
            return RadioPropagationModel.IsInMaintenanceWindow(BeaconData.Stations[index].Schedule, manager.CampaignUtc);
        }

        private static bool IsStationCurrentlyReachable(int index)
        {
            StationManager manager = SonneController.Instance?.StationManager;
            if (manager == null || !manager.HasPosition)
                return true;

            BeaconStation station = BeaconData.Stations[index];
            if (!RadioPropagationModel.IsStationOnAir(station, manager.CampaignUtc))
                return false;

            float? freq = station.History.IsNotNull() && station.History.Length.IsPositive()
                ? station.History[0].FrequencyKHz
                : null;
            if (!freq.HasValue)
                return false;

            float distKm = GeoMath.HaversineKm(
                manager.PlayerLatitude, manager.PlayerLongitude,
                (float)station.Latitude, (float)station.Longitude);
            return RadioPropagationModel.ComputeDistanceGain(distKm, station.PowerW, freq.Value, manager.IsNight) > 0f;
        }

        private static BeaconStationRole GetStationRole(int index)
        {
            if (index < 0 || index >= BeaconData.Stations.Length)
                return BeaconStationRole.DirectionalSonne;
            return BeaconData.Stations[index].Role;
        }

        private Sprite GetBroadcastIconSprite()
        {
            if (broadcastIconSprite == null)
            {
                broadcastIconSprite = CreateProceduralSprite(
                    "RadioNavBroadcastIcon",
                    RadioStationIconPixels.BuildBroadcastTowerRgba(RadioStationIconPixels.DefaultSize),
                    out broadcastIconTexture);
            }
            return broadcastIconSprite;
        }

        private Sprite GetNavalCwIconSprite()
        {
            if (navalCwIconSprite == null)
            {
                navalCwIconSprite = CreateProceduralSprite(
                    "RadioNavNavalCwIcon",
                    RadioStationIconPixels.BuildNavalCwRgba(RadioStationIconPixels.DefaultSize),
                    out navalCwIconTexture);
            }
            return navalCwIconSprite;
        }

        protected override void OnMarkerDestroy()
        {
            if (broadcastIconSprite != null)
            {
                Destroy(broadcastIconSprite);
                broadcastIconSprite = null;
            }
            if (broadcastIconTexture != null)
            {
                Destroy(broadcastIconTexture);
                broadcastIconTexture = null;
            }
            if (navalCwIconSprite != null)
            {
                Destroy(navalCwIconSprite);
                navalCwIconSprite = null;
            }
            if (navalCwIconTexture != null)
            {
                Destroy(navalCwIconTexture);
                navalCwIconTexture = null;
            }
        }

        private static Sprite CreateProceduralSprite(string name, byte[] rgba, out Texture2D texture)
        {
            int size = RadioStationIconPixels.DefaultSize;
            texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = name,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave
            };
            texture.LoadRawTextureData(rgba);
            texture.Apply(false, true);
            Sprite sprite = Sprite.Create(
                texture,
                new Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.5f),
                size);
            sprite.name = name;
            sprite.hideFlags = HideFlags.DontSave;
            return sprite;
        }

        protected override Sprite LoadIconSprite()
        {
            if (resourceManager != null)
            {
                // IconSonne prefab: SpriteRenderer or UI Image carrying the
                // sprite — the exact structure of the proven IconLighthouse.
                Resource<GameObject> prefab = resourceManager.RetrieveAsset<GameObject>(IconPrefabName, this, false);
                if (prefab.Valid && prefab.Asset != null)
                {
                    var image = prefab.Asset.GetComponent<UnityEngine.UI.Image>();
                    if (image != null && image.sprite != null)
                        return image.sprite;
                    var spriteRenderer = prefab.Asset.GetComponent<SpriteRenderer>();
                    if (spriteRenderer != null && spriteRenderer.sprite != null)
                        return spriteRenderer.sprite;
                }

                Resource<Sprite> direct = resourceManager.RetrieveAsset<Sprite>(IconSpriteFallback, this, false);
                if (direct.Valid && direct.Asset != null)
                    return direct.Asset;

                // Last resort: the texture behind the sprite import, wrapped in
                // a runtime sprite (bundle lookups never resolve sub-assets).
                Resource<Texture2D> texture = resourceManager.RetrieveAsset<Texture2D>(IconSpriteFallback, this, false);
                if (texture.Valid && texture.Asset != null)
                    return Sprite.Create(texture.Asset,
                        new Rect(0f, 0f, texture.Asset.width, texture.Asset.height),
                        new Vector2(0.5f, 0.5f));
            }

            // F229: ResourceManager cannot see the mod bundle, so the loads
            // above return null in a normal session — resolve the icon from
            // the bundle the mod itself loaded (prefab Image/SpriteRenderer,
            // else the bare 'sone' sprite/texture).
            Sprite fromBundle = LoadBundleIconSprite(IconPrefabName, IconSpriteFallback);
            if (fromBundle != null)
                return fromBundle;

            if (!iconWarned)
            {
                iconWarned = true;
                Debug.LogWarning(LogPrefix + " station icon '" + IconPrefabName + "'/'" +
                    IconSpriteFallback + "' not found in bundle; station marker icons will be blank");
            }
            return null;
        }
    }
}
