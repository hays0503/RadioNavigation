using System;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Procedural 3D mesh generator for hardbound Kriegsmarine manuals:
    /// symmetric hardcover boards, curved closed spine, flat open spine with headbands,
    /// fanned layered page blocks, shared-valley arched static pages (exact 0..1 UVs for TOC),
    /// two-sided 16x10 turning leaf, and curved TOC hover highlight strip.
    /// </summary>
    internal static class BookMeshBuilder
    {
        internal const float PageWidthM = 0.165f;
        internal const float PageHeightM = 0.233f;
        internal const float CoverRimM = 0.0045f;
        internal const float CoverOverhangM = CoverRimM;
        internal const float CoverThicknessM = 0.0030f;
        internal const float MaxBlockThicknessM = 0.012f;
        internal const float SpineGutterY = 0.0014f;
        internal const float SpineBulgeM = 0.0062f;

        internal const int StaticSegX = 16;
        internal const int StaticSegY = 2;
        internal const int TurningSegX = 16;
        internal const int TurningSegY = 10;
        internal const int BlockSegX = 12;

        internal static Mesh CreateCoverMesh(float pageW, float pageH, float sideOverhang, float vertOverhang, float thickness, bool isFront)
        {
            float w = pageW + sideOverhang;
            float h = pageH + vertOverhang * 2f;
            float y0 = isFront ? 0f : -thickness;
            float y1 = isFront ? thickness : 0f;
            float z0 = -h * 0.5f;
            float z1 = h * 0.5f;
            return CreateBoxMesh(isFront ? "BookCoverFront" : "BookCoverBack", 0f, w, y0, y1, z0, z1, isFront);
        }

        internal static Mesh CreateClosedSpineMesh(float pageH, float vertOverhang, float blockThickness, float coverThickness)
        {
            const int arcSegs = 8;
            float h = pageH + vertOverhang * 2f;
            float z0 = -h * 0.5f;
            float z1 = h * 0.5f;
            float yBot = -coverThickness;
            float yTop = blockThickness + coverThickness;
            float yMid = (yBot + yTop) * 0.5f;
            float yRad = (yTop - yBot) * 0.5f;

            // Curved outer arc + inner flat back + 2 fan endcaps
            int ringPts = arcSegs + 1;
            int stripVerts = ringPts * 2;
            int capVerts = (ringPts + 1) * 2;
            Vector3[] verts = new Vector3[stripVerts + capVerts];
            Vector2[] uvs = new Vector2[stripVerts + capVerts];

            for (int i = 0; i < ringPts; i++)
            {
                float t = (float)i / arcSegs;
                float theta = t * Mathf.PI;
                float x = -SpineBulgeM * Mathf.Sin(theta);
                float y = yMid - yRad * Mathf.Cos(theta);
                verts[i * 2] = new Vector3(x, y, z0);
                verts[i * 2 + 1] = new Vector3(x, y, z1);
                uvs[i * 2] = new Vector2(t, 0f);
                uvs[i * 2 + 1] = new Vector2(t, 1f);
            }

            int[] tris = new int[arcSegs * 6 + arcSegs * 6];
            int p = 0;
            // Outer curved spine normals must face -X (outward in Unity left-handed coords: (b-a)x(c-a) = (+Z)x(+Y) = -X)
            for (int i = 0; i < arcSegs; i++)
            {
                int a = i * 2;
                int b = a + 1;
                int c = a + 2;
                int d = a + 3;
                tris[p++] = a; tris[p++] = b; tris[p++] = d;
                tris[p++] = a; tris[p++] = d; tris[p++] = c;
            }

            int botBase = stripVerts;
            int topBase = stripVerts + ringPts + 1;
            verts[botBase] = new Vector3(0f, yMid, z0);
            verts[topBase] = new Vector3(0f, yMid, z1);
            uvs[botBase] = new Vector2(0.5f, 0.5f);
            uvs[topBase] = new Vector2(0.5f, 0.5f);
            for (int i = 0; i < ringPts; i++)
            {
                verts[botBase + 1 + i] = verts[i * 2];
                verts[topBase + 1 + i] = verts[i * 2 + 1];
                uvs[botBase + 1 + i] = new Vector2(0.2f, 0.2f);
                uvs[topBase + 1 + i] = new Vector2(0.2f, 0.2f);
            }
            for (int i = 0; i < arcSegs; i++)
            {
                tris[p++] = botBase; tris[p++] = botBase + 1 + i; tris[p++] = botBase + 2 + i;
                tris[p++] = topBase; tris[p++] = topBase + 2 + i; tris[p++] = topBase + 1 + i;
            }

            Mesh mesh = new Mesh { name = "BookSpineClosed" };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateTangents(); // cover normal maps need tangent frames
            mesh.RecalculateBounds();
            return mesh;
        }

        internal static Mesh CreateOpenSpineMesh(float pageH, float vertOverhang, float coverThickness)
        {
            float h = pageH + vertOverhang * 2f;
            return CreateBoxMesh("BookSpineOpen", -0.0085f, 0.0085f, -coverThickness - 0.0004f, 0.0004f, -h * 0.5f, h * 0.5f);
        }

        internal static Mesh CreateSpineCreaseMesh(float pageH)
        {
            float z0 = -pageH * 0.5f;
            float z1 = pageH * 0.5f;
            const float halfW = 0.0030f;
            Vector3[] v =
            {
                new Vector3(-halfW, SpineGutterY + 0.00025f, z0),
                new Vector3(-halfW, SpineGutterY + 0.00025f, z1),
                new Vector3(0f, SpineGutterY - 0.0002f, z1),
                new Vector3(0f, SpineGutterY - 0.0002f, z0),
                new Vector3(halfW, SpineGutterY + 0.00025f, z1),
                new Vector3(halfW, SpineGutterY + 0.00025f, z0)
            };
            Vector2[] uv =
            {
                new Vector2(0f, 0f), new Vector2(0f, 1f),
                new Vector2(0.5f, 1f), new Vector2(0.5f, 0f),
                new Vector2(1f, 1f), new Vector2(1f, 0f)
            };
            int[] t = { 0, 1, 2, 0, 2, 3, 3, 2, 4, 3, 4, 5 };
            Mesh mesh = new Mesh { name = "SpineCrease" };
            mesh.vertices = v;
            mesh.uv = uv;
            mesh.triangles = t;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        internal static Mesh CreateStaticPageMesh(float pageW, float pageH, bool isLeft)
        {
            int cols = StaticSegX + 1;
            int rows = StaticSegY + 1;
            Vector3[] verts = new Vector3[cols * rows];
            Vector2[] uvs = new Vector2[cols * rows];
            int[] tris = new int[StaticSegX * StaticSegY * 6];

            for (int r = 0; r < rows; r++)
            {
                float v = (float)r / StaticSegY;
                for (int c = 0; c < cols; c++)
                {
                    float u = (float)c / StaticSegX;
                    uvs[r * cols + c] = new Vector2(u, v);
                }
            }

            FillGridTriangles(tris, StaticSegX, StaticSegY, cols, false);
            Mesh mesh = new Mesh { name = isLeft ? "StaticPageLeft" : "StaticPageRight" };
            mesh.MarkDynamic();
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            UpdateStaticPageMesh(mesh, verts, pageW, pageH, isLeft, BookPageCurlMath.OpenMinEdgeHeightM, 1f);
            return mesh;
        }

        internal static void UpdateStaticPageMesh(
            Mesh mesh,
            Vector3[] scratchVerts,
            float pageW,
            float pageH,
            bool isLeft,
            float sideEdgeHeight,
            float archScale)
        {
            int cols = StaticSegX + 1;
            int rows = StaticSegY + 1;
            for (int r = 0; r < rows; r++)
            {
                float v = (float)r / StaticSegY;
                for (int c = 0; c < cols; c++)
                {
                    float u = (float)c / StaticSegX;
                    float x, y, z;
                    BookPageCurlMath.EvaluateStaticPagePoint(
                        pageW, pageH, isLeft, u, v, sideEdgeHeight, archScale, out x, out y, out z);
                    scratchVerts[r * cols + c] = new Vector3(x, SpineGutterY + y, z);
                }
            }
            mesh.vertices = scratchVerts;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        /// <summary>
        /// Builds a contoured page-stack block underneath a static page:
        /// outer fanned fore-edge bevel (visible from above like a real open book),
        /// top head-edge and bottom tail-edge hugging the arched page contour.
        /// </summary>
        internal static Mesh CreateFannedPageBlockMesh(float pageW, float pageH, bool isLeft, out Vector3[] scratchVerts)
        {
            int cols = BlockSegX + 1;
            // Layout:
            // [0 .. 3]                       : outer fore-edge bevel quad (4 verts)
            // [4 .. 4 + 2*cols - 1]          : bottom tail-edge strip (2*cols verts)
            // [4 + 2*cols .. 4 + 4*cols - 1] : top head-edge strip (2*cols verts)
            int totalVerts = 4 + cols * 4;
            scratchVerts = new Vector3[totalVerts];
            Vector2[] uvs = new Vector2[totalVerts];

            // Outer fore-edge bevel UVs: page_edge.png stripes vary along V, so V sweeps top->bottom across layers.
            uvs[0] = new Vector2(0f, 0f);
            uvs[1] = new Vector2(1f, 0f);
            uvs[2] = new Vector2(1f, 1f);
            uvs[3] = new Vector2(0f, 1f);

            int tailBase = 4;
            int headBase = 4 + cols * 2;
            for (int c = 0; c < cols; c++)
            {
                float t = (float)c / BlockSegX;
                uvs[tailBase + c * 2] = new Vector2(t, 0f);
                uvs[tailBase + c * 2 + 1] = new Vector2(t, 1f);
                uvs[headBase + c * 2] = new Vector2(t, 0f);
                uvs[headBase + c * 2 + 1] = new Vector2(t, 1f);
            }

            int[] tris = new int[6 + BlockSegX * 12];
            int p = 0;
            // Fore-edge bevel facing outward & slightly upward
            if (isLeft)
            {
                tris[p++] = 0; tris[p++] = 2; tris[p++] = 1;
                tris[p++] = 0; tris[p++] = 3; tris[p++] = 2;
            }
            else
            {
                tris[p++] = 0; tris[p++] = 1; tris[p++] = 2;
                tris[p++] = 0; tris[p++] = 2; tris[p++] = 3;
            }

            for (int c = 0; c < BlockSegX; c++)
            {
                int a = tailBase + c * 2;
                int b = a + 1;
                int c2 = a + 2;
                int d = a + 3;
                // Tail edge (z = z0) outward normal is -Z
                if (isLeft)
                {
                    tris[p++] = a; tris[p++] = b; tris[p++] = d;
                    tris[p++] = a; tris[p++] = d; tris[p++] = c2;
                }
                else
                {
                    tris[p++] = a; tris[p++] = c2; tris[p++] = d;
                    tris[p++] = a; tris[p++] = d; tris[p++] = b;
                }

                int ha = headBase + c * 2;
                int hb = ha + 1;
                int hc = ha + 2;
                int hd = ha + 3;
                // Head edge (z = z1) outward normal is +Z
                if (isLeft)
                {
                    tris[p++] = ha; tris[p++] = hc; tris[p++] = hd;
                    tris[p++] = ha; tris[p++] = hd; tris[p++] = hb;
                }
                else
                {
                    tris[p++] = ha; tris[p++] = hb; tris[p++] = hd;
                    tris[p++] = ha; tris[p++] = hd; tris[p++] = hc;
                }
            }

            Mesh mesh = new Mesh { name = isLeft ? "FannedBlockLeft" : "FannedBlockRight" };
            mesh.MarkDynamic();
            mesh.vertices = scratchVerts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            UpdateFannedPageBlockMesh(mesh, scratchVerts, pageW, pageH, isLeft, MaxBlockThicknessM * 0.5f, 1f);
            return mesh;
        }

        internal static void UpdateFannedPageBlockMesh(
            Mesh mesh,
            Vector3[] verts,
            float pageW,
            float pageH,
            bool isLeft,
            float sideEdgeHeight,
            float archScale)
        {
            float sign = isLeft ? -1f : 1f;
            float z0 = -pageH * 0.5f;
            float z1 = pageH * 0.5f;
            float effW = BookPageCurlMath.ComputeEffectiveOpenPageWidth(pageW, archScale);
            float topEdgeY = Mathf.Max(0.0006f, SpineGutterY + sideEdgeHeight - 0.00025f);
            float innerX = sign * effW;
            // Lower stacked sheets sit flush at full pageW while the arched top sheet pulls in to effW,
            // creating a physically accurate fanned paper bevel inside the symmetric 4.5 mm cover rim.
            float outerX = sign * pageW;

            // Outer fore-edge bevel: top at (innerX, topEdgeY), base at (outerX, 0)
            verts[0] = new Vector3(innerX, topEdgeY, z0);
            verts[1] = new Vector3(innerX, topEdgeY, z1);
            verts[2] = new Vector3(outerX, 0f, z1);
            verts[3] = new Vector3(outerX, 0f, z0);

            int cols = BlockSegX + 1;
            int tailBase = 4;
            int headBase = 4 + cols * 2;
            for (int c = 0; c < cols; c++)
            {
                float d = (float)c / BlockSegX;
                float u = isLeft ? (1f - d) : d;
                float px, py, pz;
                BookPageCurlMath.EvaluateStaticPagePoint(
                    pageW, pageH, isLeft, u, 0f, sideEdgeHeight, archScale, out px, out py, out pz);
                float topY = Mathf.Max(0.0005f, SpineGutterY + py - 0.0003f);
                float baseX = sign * (d * pageW);

                verts[tailBase + c * 2] = new Vector3(px, topY, z0);
                verts[tailBase + c * 2 + 1] = new Vector3(baseX, 0f, z0);
                verts[headBase + c * 2] = new Vector3(px, topY, z1);
                verts[headBase + c * 2 + 1] = new Vector3(baseX, 0f, z1);
            }

            mesh.vertices = verts;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        /// <summary>
        /// Builds a two-submesh 16x10 turning leaf:
        /// Submesh 0 = front face (faces +Y at t=0, old right page),
        /// Submesh 1 = back face (faces +Y at t=1, new left page, horizontally flipped U).
        /// </summary>
        internal static Mesh CreateTurningPageMesh(float pageW, float pageH)
        {
            int cols = TurningSegX + 1;
            int rows = TurningSegY + 1;
            int faceVertCount = cols * rows;
            Vector3[] verts = new Vector3[faceVertCount * 2];
            Vector2[] uvs = new Vector2[faceVertCount * 2];

            for (int r = 0; r < rows; r++)
            {
                float v = (float)r / TurningSegY;
                for (int c = 0; c < cols; c++)
                {
                    float u = (float)c / TurningSegX;
                    int fIdx = r * cols + c;
                    int bIdx = faceVertCount + fIdx;
                    uvs[fIdx] = new Vector2(u, v);
                    uvs[bIdx] = new Vector2(1f - u, v);
                }
            }

            int[] frontTris = new int[TurningSegX * TurningSegY * 6];
            int[] backTris = new int[TurningSegX * TurningSegY * 6];
            FillGridTriangles(frontTris, TurningSegX, TurningSegY, cols, false);
            FillGridTriangles(backTris, TurningSegX, TurningSegY, cols, true, faceVertCount);

            Mesh mesh = new Mesh { name = "TurningPageLeaf" };
            mesh.MarkDynamic();
            mesh.subMeshCount = 2;
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.SetTriangles(frontTris, 0);
            mesh.SetTriangles(backTris, 1);
            UpdateTurningPageMesh(mesh, verts, pageW, pageH, 0f, 0f, 0f);
            return mesh;
        }

        internal static void UpdateTurningPageMesh(
            Mesh mesh,
            Vector3[] scratchVerts,
            float pageW,
            float pageH,
            float curlT,
            float rightEdgeHeight,
            float leftEdgeHeight)
        {
            int cols = TurningSegX + 1;
            int rows = TurningSegY + 1;
            int faceVertCount = cols * rows;
            const float backOffset = 0.00025f;
            float backYDelta = backOffset * (2f * curlT - 1f);
            const float liftAboveStatic = 0.00055f;

            for (int r = 0; r < rows; r++)
            {
                float v = (float)r / TurningSegY;
                for (int c = 0; c < cols; c++)
                {
                    float u = (float)c / TurningSegX;
                    float x, y, z;
                    BookPageCurlMath.EvaluateTurningPagePoint(
                        pageW, pageH, u, v, curlT, rightEdgeHeight, leftEdgeHeight, out x, out y, out z);
                    int fIdx = r * cols + c;
                    float baseY = SpineGutterY + y + liftAboveStatic;
                    scratchVerts[fIdx] = new Vector3(x, baseY, z);
                    scratchVerts[faceVertCount + fIdx] = new Vector3(x, baseY + backYDelta, z);
                }
            }

            mesh.vertices = scratchVerts;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        internal static void UpdateTocHighlightMesh(
            Mesh mesh,
            float pageW,
            float pageH,
            bool isLeft,
            float sideEdgeHeight,
            float uMin,
            float vMin,
            float uMax,
            float vMax)
        {
            const int segX = 8;
            int cols = segX + 1;
            Vector3[] verts = new Vector3[cols * 2];
            Vector2[] uvs = new Vector2[cols * 2];
            int[] tris = new int[segX * 6];
            const float liftY = SpineGutterY + 0.00085f;

            for (int c = 0; c < cols; c++)
            {
                float t = (float)c / segX;
                float u = uMin + (uMax - uMin) * t;
                float x0, y0, z0, x1, y1, z1;
                BookPageCurlMath.EvaluateStaticPagePoint(pageW, pageH, isLeft, u, vMin, sideEdgeHeight, 1f, out x0, out y0, out z0);
                BookPageCurlMath.EvaluateStaticPagePoint(pageW, pageH, isLeft, u, vMax, sideEdgeHeight, 1f, out x1, out y1, out z1);
                verts[c] = new Vector3(x0, y0 + liftY, z0);
                verts[cols + c] = new Vector3(x1, y1 + liftY, z1);
                uvs[c] = new Vector2(t, 0f);
                uvs[cols + c] = new Vector2(t, 1f);
            }

            FillGridTriangles(tris, segX, 1, cols, false);
            mesh.Clear();
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
        }

        private static void FillGridTriangles(int[] tris, int segX, int segY, int cols, bool flipWinding, int baseOffset = 0)
        {
            int p = 0;
            for (int r = 0; r < segY; r++)
            {
                for (int c = 0; c < segX; c++)
                {
                    int bl = baseOffset + r * cols + c;
                    int br = bl + 1;
                    int tl = bl + cols;
                    int tr = tl + 1;
                    if (!flipWinding)
                    {
                        tris[p++] = bl; tris[p++] = tl; tris[p++] = tr;
                        tris[p++] = bl; tris[p++] = tr; tris[p++] = br;
                    }
                    else
                    {
                        tris[p++] = bl; tris[p++] = tr; tris[p++] = tl;
                        tris[p++] = bl; tris[p++] = br; tris[p++] = tr;
                    }
                }
            }
        }

        private static Mesh CreateBoxMesh(
            string name,
            float x0, float x1,
            float y0, float y1,
            float z0, float z1,
            bool splitTopFace = false)
        {
            Vector3[] v = new Vector3[24];
            Vector2[] uv = new Vector2[24];
            int[] t = new int[36];

            AddQuad(v, uv, t, 0,
                new Vector3(x0, y1, z0), new Vector3(x0, y1, z1),
                new Vector3(x1, y1, z1), new Vector3(x1, y1, z0));
            AddQuad(v, uv, t, 1,
                new Vector3(x0, y0, z1), new Vector3(x0, y0, z0),
                new Vector3(x1, y0, z0), new Vector3(x1, y0, z1));
            AddQuad(v, uv, t, 2,
                new Vector3(x1, y0, z0), new Vector3(x1, y1, z0),
                new Vector3(x1, y1, z1), new Vector3(x1, y0, z1));
            AddQuad(v, uv, t, 3,
                new Vector3(x0, y0, z1), new Vector3(x0, y1, z1),
                new Vector3(x0, y1, z0), new Vector3(x0, y0, z0));
            AddQuad(v, uv, t, 4,
                new Vector3(x1, y0, z1), new Vector3(x1, y1, z1),
                new Vector3(x0, y1, z1), new Vector3(x0, y0, z1));
            AddQuad(v, uv, t, 5,
                new Vector3(x0, y0, z0), new Vector3(x0, y1, z0),
                new Vector3(x1, y1, z0), new Vector3(x1, y0, z0));

            Mesh mesh = new Mesh { name = name };
            mesh.vertices = v;
            mesh.uv = uv;
            if (splitTopFace)
            {
                int[] topTris = new int[6];
                int[] restTris = new int[30];
                Array.Copy(t, 0, topTris, 0, 6);
                Array.Copy(t, 6, restTris, 0, 30);
                mesh.subMeshCount = 2;
                mesh.SetTriangles(topTris, 0);
                mesh.SetTriangles(restTris, 1);
            }
            else
            {
                mesh.triangles = t;
            }
            mesh.RecalculateNormals();
            mesh.RecalculateTangents(); // cover normal maps need tangent frames
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AddQuad(
            Vector3[] verts, Vector2[] uvs, int[] tris,
            int faceIdx,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int vi = faceIdx * 4;
            int ti = faceIdx * 6;
            verts[vi] = a;
            verts[vi + 1] = b;
            verts[vi + 2] = c;
            verts[vi + 3] = d;
            uvs[vi] = new Vector2(0f, 0f);
            uvs[vi + 1] = new Vector2(0f, 1f);
            uvs[vi + 2] = new Vector2(1f, 1f);
            uvs[vi + 3] = new Vector2(1f, 0f);
            tris[ti] = vi;
            tris[ti + 1] = vi + 1;
            tris[ti + 2] = vi + 2;
            tris[ti + 3] = vi;
            tris[ti + 4] = vi + 2;
            tris[ti + 5] = vi + 3;
        }
    }
}
