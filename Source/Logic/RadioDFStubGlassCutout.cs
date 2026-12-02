using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>Removes the old receiver window from a stock mesh shared with other instruments.</summary>
    internal sealed class RadioDFStubGlassCutout : IDisposable
    {
        private readonly MeshFilter filter;
        private readonly Mesh original;
        private readonly Mesh replacement;

        private RadioDFStubGlassCutout(MeshFilter filter, Mesh original, Mesh replacement)
        {
            this.filter = filter;
            this.original = original;
            this.replacement = replacement;
            filter.sharedMesh = replacement;
        }

        internal static RadioDFStubGlassCutout TryApply(Transform radioRoom, T3StubCutoutBoxes boxes)
        {
            Transform visualRoom = RadioDFStubRemover.FindTypeIXVisualRoom(radioRoom);
            Transform glass = visualRoom != null ? visualRoom.Find("Radio Room Glass 01") : null;
            if (glass == null)
                return null;

            MeshFilter filter = glass.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null)
                return null;

            Mesh original = filter.sharedMesh;
            try
            {
                Matrix4x4 meshToRoom = radioRoom.worldToLocalMatrix * glass.localToWorldMatrix;
                var bounds = new Bounds();
                bounds.SetMinMax(new Vector3(boxes.MinX, boxes.MinY, boxes.MinZ),
                    new Vector3(boxes.MaxX, boxes.MaxY, boxes.MaxZ));
                Mesh replacement = BuildCutout(original, meshToRoom, bounds);
                return replacement != null ? new RadioDFStubGlassCutout(filter, original, replacement) : null;
            }
            catch (Exception ex)
            {
                if (WarnOnce.ShouldLog("RadioDFStubGlassCutout"))
                    Debug.LogWarning("[RadioNav][DF] Could not trim the original radio glass: " + ex.Message);
                return null;
            }
        }

        private static Mesh BuildCutout(Mesh source, Matrix4x4 meshToRoom, Bounds bounds)
        {
            if (!SystemInfo.supportsAsyncGPUReadback || source.subMeshCount != 1
                || source.GetVertexAttributeFormat(VertexAttribute.Position) != VertexAttributeFormat.Float32
                || source.GetVertexAttributeDimension(VertexAttribute.Position) != 3)
                return null;

            SubMeshDescriptor subMesh = source.GetSubMesh(0);
            if (subMesh.topology != MeshTopology.Triangles)
                return null;

            byte[][] streams = new byte[source.vertexBufferCount][];
            for (int stream = 0; stream < streams.Length; stream++)
                streams[stream] = ReadBuffer(source.GetVertexBuffer(stream));

            bool[] inside = FindVerticesInReceiver(source, meshToRoom, bounds, streams);
            byte[] sourceIndices = ReadBuffer(source.GetIndexBuffer());
            int indexSize = source.indexFormat == IndexFormat.UInt16 ? 2 : 4;
            List<int> remaining = KeepOutsideTriangles(sourceIndices, indexSize, subMesh, inside);
            if (remaining.Count == subMesh.indexCount || remaining.Count == 0)
                return null;

            return CreateReplacement(source, streams, remaining);
        }

        private static byte[] ReadBuffer(GraphicsBuffer buffer)
        {
            using (buffer)
            {
                AsyncGPUReadbackRequest request = AsyncGPUReadback.Request(buffer);
                request.WaitForCompletion();
                if (request.hasError)
                    throw new InvalidOperationException("GPU mesh readback failed.");
                return request.GetData<byte>().ToArray();
            }
        }

        private static bool[] FindVerticesInReceiver(Mesh source, Matrix4x4 meshToRoom, Bounds bounds, byte[][] streams)
        {
            int stream = source.GetVertexAttributeStream(VertexAttribute.Position);
            int offset = source.GetVertexAttributeOffset(VertexAttribute.Position);
            int stride = source.GetVertexBufferStride(stream);
            byte[] data = streams[stream];
            bool[] inside = new bool[source.vertexCount];
            for (int i = 0; i < inside.Length; i++, offset += stride)
            {
                var position = new Vector3(BitConverter.ToSingle(data, offset),
                    BitConverter.ToSingle(data, offset + 4), BitConverter.ToSingle(data, offset + 8));
                inside[i] = bounds.Contains(meshToRoom.MultiplyPoint3x4(position));
            }
            return inside;
        }

        private static List<int> KeepOutsideTriangles(byte[] indices, int indexSize, SubMeshDescriptor subMesh, bool[] inside)
        {
            var remaining = new List<int>(subMesh.indexCount);
            int start = subMesh.indexStart;
            int end = start + subMesh.indexCount;
            for (int i = start; i < end; i += 3)
            {
                int a = ReadIndex(indices, i, indexSize) + subMesh.baseVertex;
                int b = ReadIndex(indices, i + 1, indexSize) + subMesh.baseVertex;
                int c = ReadIndex(indices, i + 2, indexSize) + subMesh.baseVertex;
                if (inside[a] && inside[b] && inside[c])
                    continue;
                remaining.Add(a);
                remaining.Add(b);
                remaining.Add(c);
            }
            return remaining;
        }

        private static int ReadIndex(byte[] indices, int index, int indexSize)
        {
            int offset = index * indexSize;
            return indexSize == 2 ? BitConverter.ToUInt16(indices, offset) : BitConverter.ToInt32(indices, offset);
        }

        private static Mesh CreateReplacement(Mesh source, byte[][] streams, List<int> remaining)
        {
            var result = new Mesh { name = source.name + " (T3GlassCut)", indexFormat = source.indexFormat };
            try
            {
                result.SetVertexBufferParams(source.vertexCount, source.GetVertexAttributes());
                for (int stream = 0; stream < streams.Length; stream++)
                {
                    byte[] data = streams[stream];
                    result.SetVertexBufferData(data, 0, 0, data.Length, stream, MeshUpdateFlags.DontRecalculateBounds);
                }
                result.SetIndices(remaining, MeshTopology.Triangles, 0, false);
                result.bounds = source.bounds;
                return result;
            }
            catch
            {
                Object.Destroy(result);
                throw;
            }
        }

        public void Dispose()
        {
            if (filter != null && filter.sharedMesh == replacement)
                filter.sharedMesh = original;
            Object.Destroy(replacement);
        }
    }
}
