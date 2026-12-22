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
        private const string HookKey = "T3PLLa38Save";
        private SavesManager manager;
        private T3PLLa38SaveSnapshot pending;

        internal bool IsLoading { get; private set; }

        internal void Install()
        {
            SavesManager resolved = ScriptableObjectSingleton.LoadSingleton<SavesManager>();
            if (resolved == null || resolved == manager)
                return;
            Uninstall();
            SaveHooks.Attach(resolved, HookKey,
                loadingInitialization: OnLoadingInitialization,
                loaded: OnLoaded,
                savingStarted: OnSavingStarted,
                legacyOwner: typeof(T3PLLa38SavePersistence));
            manager = resolved;
        }

        internal void Uninstall()
        {
            if (manager == null)
                return;
            SaveHooks.Detach(manager, HookKey);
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
            RadioDirectionFinderController.SeatedForSave?.OnDisable();
        }

        private void OnLoaded(Queue<Action> queue)
        {
            IsLoading = true;
            SaveHooks.Enqueue(queue, HookKey, ReadSave, atTail: true);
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
            RadioDirectionFinderController.SeatedForSave?.LeaveBeforeSaving();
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
    }
}
