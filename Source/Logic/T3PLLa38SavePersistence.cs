using System;
using System.Collections.Generic;
using System.Reflection;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Core.Serialization;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace UBOAT.Mods.RadioNavigation
{
    internal sealed class T3PLLa38SavePersistence
    {
        private SavesManager manager;
        private T3PLLa38SaveSnapshot pending;

        internal bool IsLoading { get; private set; }

        internal void Install()
        {
            SavesManager resolved = ScriptableObjectSingleton.LoadSingleton<SavesManager>();
            if (resolved == null || resolved == manager)
                return;
            Uninstall();
            PurgeHandler(resolved, "LoadingInitialization", nameof(OnLoadingInitialization));
            PurgeHandler(resolved, "Loaded", nameof(OnLoaded));
            PurgeHandler(resolved, "SavingStarted", nameof(OnSavingStarted));
            resolved.LoadingInitialization += OnLoadingInitialization;
            resolved.Loaded += OnLoaded;
            resolved.SavingStarted += OnSavingStarted;
            manager = resolved;
        }

        internal void Uninstall()
        {
            if (manager == null)
                return;
            manager.LoadingInitialization -= OnLoadingInitialization;
            manager.Loaded -= OnLoaded;
            manager.SavingStarted -= OnSavingStarted;
            manager = null;
        }

        internal void RestorePending(T3PLLa38Rig rig)
        {
            if (pending == null || rig == null)
                return;
            rig.RestoreSaveState(pending);
            pending = null;
        }

        private void OnLoadingInitialization()
        {
            IsLoading = true;
            pending = null;
            RadioBearingLopMapLines.Shared.ResetSession();
            RadioDirectionFinderController seat = UnityEngine.Object.FindObjectOfType<RadioDirectionFinderController>();
            if (seat.IsNotNull())
                seat.OnDisable();
        }

        private void OnLoaded(Queue<Action> queue)
        {
            IsLoading = true;
            if (queue == null)
                ReadSave();
            else
                queue.Enqueue(() => queue.Enqueue(ReadSave));
        }

        private void ReadSave()
        {
            T3PLLa38SaveData carrier = UnityEngine.Object.FindObjectOfType<T3PLLa38SaveData>();
            if (carrier == null || !T3PLLa38SaveSnapshot.TryDecode(carrier.Payload, out pending))
            {
                pending = new T3PLLa38SaveSnapshot();
                if (carrier != null)
                    Debug.LogWarning("[RadioNav][DF Save] Invalid receiver payload; using default settings.");
            }
            RadioBearingLopMapLines.Shared.TryAdopt();
            IsLoading = false;
        }

        private void OnSavingStarted()
        {
            RadioDirectionFinderController seat = UnityEngine.Object.FindObjectOfType<RadioDirectionFinderController>();
            if (seat.IsNotNull())
                seat.LeaveBeforeSaving();
            T3PLLa38Rig rig = T3PLLa38Rig.Instance;
            T3PLLa38SaveSnapshot snapshot = pending ?? (rig != null ? rig.CaptureSaveState() : null);
            if (snapshot == null || IsLoading)
                return;

            T3PLLa38SaveData carrier = UnityEngine.Object.FindObjectOfType<T3PLLa38SaveData>();
            if (carrier == null)
            {
                Scene scene = SceneManager.GetSceneByName("Main Scene");
                if (!scene.IsValid() || !scene.isLoaded)
                    return;
                var go = new GameObject("RadioNav T3PLLa38 Save State");
                SceneManager.MoveGameObjectToScene(go, scene);
                carrier = go.AddComponent<T3PLLa38SaveData>();
            }
            carrier.Payload = snapshot.Encode();
        }

        private static void PurgeHandler(SavesManager target, string eventName, string method)
        {
            FieldInfo field = typeof(SavesManager).GetField(eventName, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null)
                return;
            field.SetValue(target, SceneEventHandlerPurge.RemoveAll(
                field.GetValue(target) as Delegate, typeof(T3PLLa38SavePersistence).FullName, method));
        }
    }
}
