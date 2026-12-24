using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Stands a sky layer where the sky is in the present frame. A layer mesh is
    /// built on a unit sphere for one sidereal time and latitude; its transform
    /// carries it to the eye, to the shell radius and to the present sky. Every
    /// layer comes through here every frame, so they cannot part.
    /// </summary>
    internal static class SkyShell
    {
        public static void Place(Transform layer, Camera cam, SkyTurn turn)
        {
            layer.SetPositionAndRotation(cam.transform.position, Rotation(turn));
            layer.localScale = Vector3.one * CameraResolver.SafeRadius(cam);
        }

        public static Quaternion Rotation(SkyTurn turn)
        {
            return new Quaternion(turn.X, turn.Y, turn.Z, turn.W);
        }
    }
}
