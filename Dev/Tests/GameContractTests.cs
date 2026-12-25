using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    // Integration tests pinning the mod<->game contract against the installed
    // com.uboat.game.dll (metadata-only reflection, nothing is executed).
    // If the game updates and renames/removes members the mod depends on,
    // these tests go red.
    //
    // Game discovery: $UBOAT_GAME_MANAGED or the default Steam path.
    // No game found -> SkipTestException -> reported as SKIP by the custom runner.
    public class GameContractTests
    {
        private const string DefaultManagedDir =
            @"C:\Program Files (x86)\Steam\steamapps\common\UBOAT\UBOAT_Data\Managed";

        private const string GameAssemblyName = "com.uboat.game.dll";

        private static Assembly _game;
        private static bool _attempted;

        private static Assembly Game()
        {
            if (_game != null)
                return _game;
            if (_attempted)
                return null;
            _attempted = true;

            string dir = Environment.GetEnvironmentVariable("UBOAT_GAME_MANAGED");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                dir = Directory.Exists(DefaultManagedDir) ? DefaultManagedDir : null;
            if (dir == null)
                return null;

            var alc = new AssemblyLoadContext("radionav-game-contract", isCollectible: false);
            alc.Resolving += (ctx, name) =>
            {
                string path = Path.Combine(dir, name.Name + ".dll");
                return File.Exists(path) ? ctx.LoadFromAssemblyPath(path) : null;
            };

            try
            {
                _game = alc.LoadFromAssemblyPath(Path.Combine(dir, GameAssemblyName));
            }
            catch
            {
                _game = null;
            }
            return _game;
        }

        private static void RequireGame()
        {
            if (Game() == null)
                throw new SkipTestException(
                    "com.uboat.game.dll not found. Set UBOAT_GAME_MANAGED or install the game at the default Steam path.");
        }

        [Fact]
        public void ResourceGUI_HasGetTooltipContents_AndResourceField()
        {
            RequireGame();
            var resourceGui = Game().GetType("UBOAT.Game.UI.Resources.ResourceGUI", false);
            var resourceType = Game().GetType("UBOAT.Game.Core.Data.Resource", false);

            Assert.NotNull(resourceGui);
            Assert.NotNull(resourceType);

            var getTooltip = resourceGui.GetMethod("GetTooltipContents",
                BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null);
            Assert.NotNull(getTooltip);
            Assert.Equal(typeof(string), getTooltip.ReturnType);

            var resourceField = resourceGui.GetField("resource",
                BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(resourceField);
            Assert.Equal(resourceType, resourceField.FieldType);

            var nameProp = resourceType.GetProperty("Name",
                BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(nameProp);
            Assert.Equal(typeof(string), nameProp.PropertyType);
        }

        [Fact]
        public void PlayerShip_HasDocked_DieselEngine_ActiveEngine_AndGearIndex()
        {
            RequireGame();
            var playerShip = Game().GetType("UBOAT.Game.Scene.Entities.PlayerShip", false);
            var engineType = Game().GetType("UBOAT.Game.Scene.Items.PlayerShipEngine", false);
            var storageType = Game().GetType("UBOAT.Game.Scene.Items.Storage", false);
            var cargoType = Game().GetType("UBOAT.Game.Scene.Items.Cargo", false);

            Assert.NotNull(playerShip);
            Assert.NotNull(engineType);
            Assert.NotNull(storageType);
            Assert.NotNull(cargoType);

            var dockedProp = playerShip.GetProperty("Docked", BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(dockedProp);
            Assert.Equal(typeof(bool), dockedProp.PropertyType);

            var dieselProp = playerShip.GetProperty("DieselEngine", BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(dieselProp);
            Assert.Equal(engineType, dieselProp.PropertyType);

            var activeProp = playerShip.GetProperty("ActiveEngine", BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(activeProp);
            Assert.Equal(engineType, activeProp.PropertyType);

            var mainStorageProp = playerShip.GetProperty("MainStorage", BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(mainStorageProp);
            Assert.Equal(storageType, mainStorageProp.PropertyType);

            var gearProp = engineType.GetProperty("GearIndex", BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(gearProp);
            Assert.Equal(typeof(int), gearProp.PropertyType);

            var stationaryProp = engineType.GetProperty("LoadBatteryStationary", BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(stationaryProp);
            Assert.Equal(typeof(bool), stationaryProp.PropertyType);

            var slotCountProp = storageType.GetProperty("SlotCount", BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(slotCountProp);
            Assert.Equal(typeof(int), slotCountProp.PropertyType);

            var getItemAtMethod = storageType.GetMethod("GetItemAt", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(int) }, null);
            Assert.NotNull(getItemAtMethod);

            var countProp = cargoType.GetProperty("Count", BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(countProp);
            Assert.Equal(typeof(float), countProp.PropertyType);

            var cargoNameProp = cargoType.GetProperty("Name", BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(cargoNameProp);
            Assert.Equal(typeof(string), cargoNameProp.PropertyType);

            var consumeMethod = cargoType.GetMethod("Consume", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(float) }, null);
            Assert.NotNull(consumeMethod);
        }

        [Fact]
        public void PlayerShipPosition_Chain_Exists()
        {
            RequireGame();

            // F200: GamePlayerPositionProvider resolves the player ship through
            // Entity.playerShip (static, non-public) -> PlayerShip.SandboxPlayerShip
            // -> SandboxGroup.Position (world units). Pin the chain against the
            // installed DLL so a game update cannot silently break the fix feed.
            var entity = Game().GetType("UBOAT.Game.Scene.Entities.Entity", false);
            Assert.NotNull(entity);
            var playerShipField = entity.GetField("playerShip",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.NotNull(playerShipField);
            Assert.Equal("UBOAT.Game.Scene.Entities.PlayerShip", playerShipField.FieldType.FullName);

            var playerShip = playerShipField.FieldType;
            var sandbox = playerShip.GetProperty("SandboxPlayerShip",
                BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(sandbox);
            Assert.Equal("UBOAT.Game.Sandbox.SandboxPlayerWolfpack", sandbox.PropertyType.FullName);

            var position = sandbox.PropertyType.GetProperty("Position",
                BindingFlags.Public | BindingFlags.Instance);
            Assert.NotNull(position);
            Assert.Equal("UnityEngine.Vector2", position.PropertyType.FullName);
        }

        // Pre-flight log must stay free of "target methods not found".
        // Mirrors HarmonyPatchInstaller.ResolveTargets: ResourceGUI.GetTooltipContents.
        [Fact]
        public void HarmonyPatchTargets_ResolveExactlyAsInstallerDoes()
        {
            RequireGame();

            var resourceGui = Game().GetType("UBOAT.Game.UI.Resources.ResourceGUI", false);
            Assert.NotNull(resourceGui);

            var getTooltip = resourceGui.GetMethod("GetTooltipContents",
                BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null);
            Assert.NotNull(getTooltip);
            Assert.Equal(typeof(string), getTooltip.ReturnType);
        }

        [Fact]
        public void UJagdStopwatch_GameContracts_Exist()
        {
            RequireGame();

            var inputAxis = Game().GetType("UBOAT.Game.Core.Input.InputAxis", false);
            Assert.NotNull(inputAxis);
            Assert.NotNull(inputAxis.GetMethod("get_JustPressed", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null));
            Assert.NotNull(inputAxis.GetProperty("Name", BindingFlags.Public | BindingFlags.Instance));
            Assert.NotNull(inputAxis.GetProperty("PositiveKeys", BindingFlags.Public | BindingFlags.Instance));

            var gameTime = Game().GetType("UBOAT.Game.Core.Time.GameTime", false);
            Assert.NotNull(gameTime);
            Assert.NotNull(gameTime.GetProperty("ArtificialTimeScale", BindingFlags.Public | BindingFlags.Instance));
            Assert.NotNull(gameTime.GetProperty("Paused", BindingFlags.Public | BindingFlags.Instance));

            var lighting = Game().GetType("UBOAT.Game.Scene.Effects.PlayerShipInteriorLighting", false);
            Assert.NotNull(lighting);
            Assert.NotNull(lighting.GetProperty("DominantPreset", BindingFlags.Public | BindingFlags.Instance));

            var interactionUi = Game().GetType("UBOAT.Game.UI.IInteractionUI", false);
            Assert.NotNull(interactionUi);
            Assert.NotNull(interactionUi.GetMethod("Close", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null));
        }
    }
}
