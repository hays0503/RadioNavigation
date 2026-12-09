using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// CPU copy of a stock (non-readable) game mesh fetched back from the GPU: raw vertex streams,
    /// decoded positions and indices. Lets the mod carve pieces out of baked station meshes and
    /// rebuild them as new meshes that share the exact original vertex layout. Some stock meshes
    /// refuse the readback (their buffers were uploaded without a copy-source flag); TryRead then
    /// returns null.
    /// </summary>
    internal sealed class StockMeshData
    {
        private readonly byte[] indices;
        private readonly int indexSize;

        private StockMeshData(Mesh source, byte[][] streams, Vector3[] positions, byte[] indices)
        {
            Source = source;
            Streams = streams;
            Positions = positions;
            this.indices = indices;
            indexSize = source.indexFormat == IndexFormat.UInt16 ? 2 : 4;
        }

        internal Mesh Source { get; }

        internal byte[][] Streams { get; }

        /// <summary>Vertex positions in mesh space.</summary>
        internal Vector3[] Positions { get; }

        /// <summary>Reads the mesh back from the GPU, or returns null when unsupported or refused.</summary>
        internal static StockMeshData TryRead(Mesh source)
        {
            if (source == null || !SystemInfo.supportsAsyncGPUReadback
                || source.GetVertexAttributeFormat(VertexAttribute.Position) != VertexAttributeFormat.Float32
                || source.GetVertexAttributeDimension(VertexAttribute.Position) != 3)
                return null;
            for (int i = 0; i < source.subMeshCount; i++)
            {
                if (source.GetSubMesh(i).topology != MeshTopology.Triangles)
                    return null;
            }

            byte[][] streams = new byte[source.vertexBufferCount][];
            for (int stream = 0; stream < streams.Length; stream++)
            {
                streams[stream] = ReadBuffer(source.GetVertexBuffer(stream));
                if (streams[stream] == null)
                    return null;
            }
            byte[] indexData = ReadBuffer(source.GetIndexBuffer());
            if (indexData == null)
                return null;
            return new StockMeshData(source, streams, DecodePositions(source, streams), indexData);
        }

        private static byte[] ReadBuffer(GraphicsBuffer buffer)
        {
            using (buffer)
            {
                AsyncGPUReadbackRequest request = AsyncGPUReadback.Request(buffer);
                request.WaitForCompletion();
                return request.hasError ? null : request.GetData<byte>().ToArray();
            }
        }

        private static Vector3[] DecodePositions(Mesh source, byte[][] streams)
        {
            int stream = source.GetVertexAttributeStream(VertexAttribute.Position);
            int offset = source.GetVertexAttributeOffset(VertexAttribute.Position);
            int stride = source.GetVertexBufferStride(stream);
            byte[] data = streams[stream];
            var positions = new Vector3[source.vertexCount];
            for (int i = 0; i < positions.Length; i++, offset += stride)
            {
                positions[i] = new Vector3(BitConverter.ToSingle(data, offset),
                    BitConverter.ToSingle(data, offset + 4), BitConverter.ToSingle(data, offset + 8));
            }
            return positions;
        }

        /// <summary>Triangle list of one submesh as absolute vertex indices (base vertex applied).</summary>
        internal List<int> ReadTriangles(int subMeshIndex)
        {
            SubMeshDescriptor subMesh = Source.GetSubMesh(subMeshIndex);
            var result = new List<int>(subMesh.indexCount);
            int end = subMesh.indexStart + subMesh.indexCount;
            for (int i = subMesh.indexStart; i < end; i++)
                result.Add(ReadIndex(i) + subMesh.baseVertex);
            return result;
        }

        private int ReadIndex(int index)
        {
            int offset = index * indexSize;
            return indexSize == 2 ? BitConverter.ToUInt16(indices, offset) : BitConverter.ToInt32(indices, offset);
        }

        /// <summary>
        /// New mesh with the source's full vertex buffer and the given triangle lists as submeshes
        /// (absolute vertex indices).
        /// </summary>
        internal Mesh CreateMesh(string name, IList<List<int>> subMeshTriangles)
        {
            var result = new Mesh { name = name, indexFormat = Source.indexFormat };
            try
            {
                result.SetVertexBufferParams(Source.vertexCount, Source.GetVertexAttributes());
                for (int stream = 0; stream < Streams.Length; stream++)
                {
                    byte[] data = Streams[stream];
                    result.SetVertexBufferData(data, 0, 0, data.Length, stream, MeshUpdateFlags.DontRecalculateBounds);
                }
                result.subMeshCount = subMeshTriangles.Count;
                for (int i = 0; i < subMeshTriangles.Count; i++)
                    result.SetIndices(subMeshTriangles[i], MeshTopology.Triangles, i, false);
                result.RecalculateBounds();
                return result;
            }
            catch
            {
                Object.Destroy(result);
                throw;
            }
        }

        /// <summary>
        /// New single-submesh mesh holding only the vertices the triangle list uses (same layout),
        /// so small pieces cut from a large station mesh do not each carry its whole vertex buffer.
        /// </summary>
        internal Mesh CreateCompactMesh(string name, List<int> triangles)
        {
            var remap = new Dictionary<int, int>();
            var used = new List<int>();
            var local = new List<int>(triangles.Count);
            for (int i = 0; i < triangles.Count; i++)
            {
                int index;
                if (!remap.TryGetValue(triangles[i], out index))
                {
                    index = used.Count;
                    remap.Add(triangles[i], index);
                    used.Add(triangles[i]);
                }
                local.Add(index);
            }

            var result = new Mesh { name = name, indexFormat = used.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            try
            {
                result.SetVertexBufferParams(used.Count, Source.GetVertexAttributes());
                for (int stream = 0; stream < Streams.Length; stream++)
                {
                    byte[] packed = PackVertices(stream, used);
                    result.SetVertexBufferData(packed, 0, 0, packed.Length, stream, MeshUpdateFlags.DontRecalculateBounds);
                }
                result.SetIndices(local, MeshTopology.Triangles, 0, false);
                result.RecalculateBounds();
                return result;
            }
            catch
            {
                Object.Destroy(result);
                throw;
            }
        }

        private byte[] PackVertices(int stream, List<int> used)
        {
            int stride = Source.GetVertexBufferStride(stream);
            byte[] source = Streams[stream];
            var packed = new byte[used.Count * stride];
            for (int i = 0; i < used.Count; i++)
                Buffer.BlockCopy(source, used[i] * stride, packed, i * stride, stride);
            return packed;
        }
    }
}
