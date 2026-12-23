using UnityEngine;
using UnityEngine.UI;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// The index beam's picture. It lies over the horizon picture and fades in
    /// across the middle of the ocular (SextantOpticsProfile) instead of
    /// starting at a sharp cut. The view material hands vertex alpha through
    /// (RadioNav/UIOpaque), so the fade is a few columns of vertices.
    /// </summary>
    internal sealed class SextantIndexView : RawImage
    {
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect rect = GetPixelAdjustedRect();
            Color32 tint = color;
            for (int i = 0; i < SextantOpticsProfile.IndexColumns; i++)
            {
                float u = SextantOpticsProfile.IndexColumn(i);
                float x = Mathf.Lerp(rect.xMin, rect.xMax,
                    Mathf.InverseLerp(uvRect.xMin, uvRect.xMax, u));
                tint.a = (byte)Mathf.RoundToInt(SextantOpticsProfile.IndexShare(u) * 255f);
                vh.AddVert(new Vector3(x, rect.yMin), tint, new Vector2(u, uvRect.yMin));
                vh.AddVert(new Vector3(x, rect.yMax), tint, new Vector2(u, uvRect.yMax));
                if (i == 0)
                    continue;
                int right = i * 2;
                vh.AddTriangle(right - 2, right - 1, right + 1);
                vh.AddTriangle(right + 1, right, right - 2);
            }
        }
    }
}
