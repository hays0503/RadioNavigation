using System;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Procedural 3D mesh generator for the radio room Morse notepad:
    /// cardboard backing, stacked paper block, top binding strip with staples,
    /// static top writing sheet, double-sided deformable flip/tear sheet,
    /// and a hexagonal wooden graphite pencil with tip at local origin.
    /// </summary>
    internal static class NotepadMeshBuilder
    {
        internal const float SheetWidthM = 0.140f;
        internal const float SheetHeightM = 0.195f;
        internal const float BackboardOverhangM = 0.0025f;
        internal const float BackboardThicknessM = 0.0024f;
        internal const float PaperStackThicknessM = 0.0082f;
        internal const float BindingHeightM = 0.018f;
        internal const float BindingExtraThicknessM = 0.0018f;
        internal const float TopSheetLiftM = 0.00035f;

        internal const int DynamicSegX = 10;
        internal const int DynamicSegY = 14;

        internal static Mesh CreateBoxMesh(
            string meshName,
            float x0,
            float x1,
            float y0,
            float y1,
            float z0,
            float z1)
        {
            Vector3[] verts = new Vector3[24];
            Vector2[] uvs = new Vector2[24];
            int[] tris = new int[36];

            int v = 0;
            int t = 0;

            Vector3 c000 = new Vector3(x0, y0, z0);
            Vector3 c001 = new Vector3(x0, y0, z1);
            Vector3 c010 = new Vector3(x0, y1, z0);
            Vector3 c011 = new Vector3(x0, y1, z1);
            Vector3 c100 = new Vector3(x1, y0, z0);
            Vector3 c101 = new Vector3(x1, y0, z1);
            Vector3 c110 = new Vector3(x1, y1, z0);
            Vector3 c111 = new Vector3(x1, y1, z1);

            // Top (+Y), Bottom (-Y), Front (-Z), Back (+Z), Left (-X), Right (+X)
            AddQuad(verts, uvs, tris, ref v, ref t, c010, c011, c111, c110);
            AddQuad(verts, uvs, tris, ref v, ref t, c001, c000, c100, c101);
            AddQuad(verts, uvs, tris, ref v, ref t, c000, c010, c110, c100);
            AddQuad(verts, uvs, tris, ref v, ref t, c101, c111, c011, c001);
            AddQuad(verts, uvs, tris, ref v, ref t, c001, c011, c010, c000);
            AddQuad(verts, uvs, tris, ref v, ref t, c100, c110, c111, c101);

            Mesh mesh = new Mesh { name = meshName };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        internal static Mesh CreateStaticTopSheetMesh(float sheetW, float sheetH)
        {
            float hx = sheetW * 0.5f;
            float hz = sheetH * 0.5f;
            Vector3[] verts =
            {
                new Vector3(-hx, 0f, -hz),
                new Vector3(-hx, 0f, hz),
                new Vector3(hx, 0f, hz),
                new Vector3(hx, 0f, -hz)
            };
            Vector2[] uvs =
            {
                new Vector2(0f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(1f, 0f)
            };
            int[] tris = { 0, 1, 2, 0, 2, 3 };

            Mesh mesh = new Mesh { name = "NotepadTopSheet" };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        internal static Mesh CreateDynamicSheetMesh(int segX, int segY)
        {
            int cols = segX + 1;
            int rows = segY + 1;
            int sideVerts = cols * rows;
            Vector3[] verts = new Vector3[sideVerts * 2];
            Vector2[] uvs = new Vector2[sideVerts * 2];

            for (int r = 0; r < rows; r++)
            {
                float v = (float)r / segY;
                for (int c = 0; c < cols; c++)
                {
                    float u = (float)c / segX;
                    int idx = r * cols + c;
                    uvs[idx] = new Vector2(u, v);
                    uvs[sideVerts + idx] = new Vector2(1f - u, v);
                }
            }

            int[] frontTris = new int[segX * segY * 6];
            int[] backTris = new int[segX * segY * 6];
            int fp = 0;
            int bp = 0;

            for (int r = 0; r < segY; r++)
            {
                for (int c = 0; c < segX; c++)
                {
                    int a = r * cols + c;
                    int b = (r + 1) * cols + c;
                    int d = (r + 1) * cols + c + 1;
                    int e = r * cols + c + 1;

                    // Front (+Y when flat)
                    frontTris[fp++] = a; frontTris[fp++] = b; frontTris[fp++] = d;
                    frontTris[fp++] = a; frontTris[fp++] = d; frontTris[fp++] = e;

                    // Back (-Y when flat)
                    int ba = sideVerts + a;
                    int bb = sideVerts + b;
                    int bd = sideVerts + d;
                    int be = sideVerts + e;
                    backTris[bp++] = ba; backTris[bp++] = bd; backTris[bp++] = bb;
                    backTris[bp++] = ba; backTris[bp++] = be; backTris[bp++] = bd;
                }
            }

            Mesh mesh = new Mesh { name = "NotepadDynamicSheet" };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.subMeshCount = 2;
            mesh.SetTriangles(frontTris, 0);
            mesh.SetTriangles(backTris, 1);
            UpdateDynamicSheetMesh(mesh, verts, segX, segY, NotepadAnimKind.FlipForward, 0f, SheetWidthM, SheetHeightM);
            return mesh;
        }

        internal static void UpdateDynamicSheetMesh(
            Mesh mesh,
            Vector3[] vertsBuffer,
            int segX,
            int segY,
            NotepadAnimKind kind,
            float progress01,
            float sheetW,
            float sheetH)
        {
            if (mesh == null)
                return;

            int cols = segX + 1;
            int rows = segY + 1;
            int sideVerts = cols * rows;
            Vector3[] verts = vertsBuffer != null && vertsBuffer.Length == sideVerts * 2
                ? vertsBuffer
                : new Vector3[sideVerts * 2];

            bool isTear = kind == NotepadAnimKind.TearOut;
            bool isForward = kind != NotepadAnimKind.FlipBackward;

            for (int r = 0; r < rows; r++)
            {
                float v = (float)r / segY;
                for (int c = 0; c < cols; c++)
                {
                    float u = (float)c / segX;
                    float x, y, z;
                    if (isTear)
                        NotepadSheetMath.EvaluateTearPoint(u, v, progress01, sheetW, sheetH, out x, out y, out z);
                    else
                        NotepadSheetMath.EvaluateFlipPoint(u, v, progress01, isForward, sheetW, sheetH, out x, out y, out z);

                    int idx = r * cols + c;
                    verts[idx] = new Vector3(x, y, z);
                    verts[sideVerts + idx] = new Vector3(x, y - 0.00018f, z);
                }
            }

            mesh.vertices = verts;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        /// <summary>
        /// Hexagonal wooden pencil along +Z with graphite tip at local origin (0,0,0).
        /// Submesh 0: painted shaft, 1: shaved wood cone, 2: graphite tip, 3: brass ferrule.
        /// </summary>
        internal static Mesh CreatePencilMesh()
        {
            const int sides = 6;
            const float radius = 0.0038f;
            const float tipLen = 0.0055f;
            const float coneLen = 0.022f;
            const float shaftEnd = 0.134f;
            const float ferruleEnd = 0.145f;

            // 5 rings of 6 vertices + tip apex + back cap center
            Vector3[] verts = new Vector3[sides * 5 + 2];
            Vector2[] uvs = new Vector2[verts.Length];
            int apexIdx = sides * 5;
            int backCapIdx = sides * 5 + 1;
            verts[apexIdx] = Vector3.zero;
            uvs[apexIdx] = new Vector2(0.5f, 0f);
            verts[backCapIdx] = new Vector3(0f, 0f, ferruleEnd);
            uvs[backCapIdx] = new Vector2(0.5f, 1f);

            float[] ringZ = { tipLen, coneLen, shaftEnd, shaftEnd, ferruleEnd };
            float[] ringR = { radius * 0.28f, radius, radius, radius * 1.04f, radius * 1.04f };

            for (int ring = 0; ring < 5; ring++)
            {
                for (int s = 0; s < sides; s++)
                {
                    float a = (float)s / sides * Mathf.PI * 2f;
                    int idx = ring * sides + s;
                    verts[idx] = new Vector3(Mathf.Cos(a) * ringR[ring], Mathf.Sin(a) * ringR[ring], ringZ[ring]);
                    uvs[idx] = new Vector2((float)s / sides, ring / 4f);
                }
            }

            int[] tipTris = BuildConeTris(apexIdx, 0, sides);
            int[] woodTris = BuildRingTris(0, sides, sides);
            int[] shaftTris = BuildRingTris(sides, sides * 2, sides);
            int[] ferruleTris = BuildFerruleTris(sides * 3, sides * 4, backCapIdx, sides);

            Mesh mesh = new Mesh { name = "NotepadPencil" };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.subMeshCount = 4;
            mesh.SetTriangles(shaftTris, 0);
            mesh.SetTriangles(woodTris, 1);
            mesh.SetTriangles(tipTris, 2);
            mesh.SetTriangles(ferruleTris, 3);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static int[] BuildConeTris(int apex, int ringStart, int sides)
        {
            int[] tris = new int[sides * 3];
            int p = 0;
            for (int s = 0; s < sides; s++)
            {
                int next = (s + 1) % sides;
                tris[p++] = apex;
                tris[p++] = ringStart + next;
                tris[p++] = ringStart + s;
            }
            return tris;
        }

        private static int[] BuildRingTris(int ringA, int ringB, int sides)
        {
            int[] tris = new int[sides * 6];
            int p = 0;
            for (int s = 0; s < sides; s++)
            {
                int next = (s + 1) % sides;
                int a = ringA + s;
                int b = ringA + next;
                int c = ringB + s;
                int d = ringB + next;
                tris[p++] = a; tris[p++] = b; tris[p++] = d;
                tris[p++] = a; tris[p++] = d; tris[p++] = c;
            }
            return tris;
        }

        private static int[] BuildFerruleTris(int ringA, int ringB, int capCenter, int sides)
        {
            int[] tris = new int[sides * 9];
            int p = 0;
            for (int s = 0; s < sides; s++)
            {
                int next = (s + 1) % sides;
                int a = ringA + s;
                int b = ringA + next;
                int c = ringB + s;
                int d = ringB + next;
                tris[p++] = a; tris[p++] = b; tris[p++] = d;
                tris[p++] = a; tris[p++] = d; tris[p++] = c;
                tris[p++] = capCenter; tris[p++] = c; tris[p++] = d;
            }
            return tris;
        }

        private static void AddQuad(
            Vector3[] verts,
            Vector2[] uvs,
            int[] tris,
            ref int v,
            ref int t,
            Vector3 p0,
            Vector3 p1,
            Vector3 p2,
            Vector3 p3)
        {
            int baseV = v;
            verts[v] = p0; uvs[v++] = new Vector2(0f, 0f);
            verts[v] = p1; uvs[v++] = new Vector2(0f, 1f);
            verts[v] = p2; uvs[v++] = new Vector2(1f, 1f);
            verts[v] = p3; uvs[v++] = new Vector2(1f, 0f);

            tris[t++] = baseV; tris[t++] = baseV + 1; tris[t++] = baseV + 2;
            tris[t++] = baseV; tris[t++] = baseV + 2; tris[t++] = baseV + 3;
        }
    }
}
