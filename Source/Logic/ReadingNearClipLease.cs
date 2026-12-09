using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Pulls a camera's near plane in while a desk book can be held close to the eye, and gives
    /// it back afterwards. The station cameras keep 0.1 m, but a book zoomed to its closest reading
    /// distance (0.13 m) tilts and arches its top edge nearer than that, and the camera clipped the
    /// page there (author report 2026-12-08: the cover showing through a cut top edge). The interior
    /// renderer copies the main camera's near plane every frame, so leasing the main camera is enough.
    /// Shared by the Navigation Table and radio desk stations.
    /// </summary>
    internal sealed class ReadingNearClipLease
    {
        internal const float ReadingNearClipM = 0.02f;

        private Camera camera;
        private float previous;

        private float Leased
        {
            get { return Mathf.Min(previous, ReadingNearClipM); }
        }

        /// <summary>Applies the lease; a value another owner set since the last tick becomes the one to restore.</summary>
        internal void Lease(Camera cam)
        {
            if (cam == null)
                return;
            if (cam != camera)
            {
                Release();
                camera = cam;
                previous = cam.nearClipPlane;
            }
            else if (!Mathf.Approximately(cam.nearClipPlane, Leased))
            {
                previous = cam.nearClipPlane;
            }
            cam.nearClipPlane = Leased;
        }

        /// <summary>Restores the near plane, unless another camera owner changed it meanwhile.</summary>
        internal void Release()
        {
            if (camera != null && Mathf.Approximately(camera.nearClipPlane, Leased))
                camera.nearClipPlane = previous;
            camera = null;
        }
    }
}
