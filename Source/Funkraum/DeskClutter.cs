using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EnigmaMod.UI
{
    /// <summary>
    /// Things the boat itself leaves on the radio desk where the Enigma's own belong. They are baked into
    /// the desk's mesh, so the desk gets a copy of that mesh without them. The game keeps no readable
    /// copy: the buffers are fetched back from the graphics card.
    /// </summary>
    internal static class DeskClutter
    {
        private static Mesh cleared;

        /// <summary>Once per boat: a desk that already has its cleared mesh is left alone, and one the
        /// card will not give back keeps its things.</summary>
        internal static void Clear(MeshFilter desk, Predicate<Bounds> drop)
        {
            if (desk == null || desk.sharedMesh == null || desk.sharedMesh == cleared) return;
            var copy = Without(desk.sharedMesh, drop);
            if (copy == null)
            {
                Debug.LogWarning("[EnigmaMod] The boat's things stay on the radio desk: its mesh cannot be read");
                return;
            }
            if (cleared != null) UnityEngine.Object.Destroy(cleared);
            desk.sharedMesh = cleared = copy;
        }

        /// <summary>A copy of the mesh without the separate pieces that <paramref name="drop"/> picks by
        /// their bounds, or null when the card refuses the read or there is nothing to drop.</summary>
        private static Mesh Without(Mesh source, Predicate<Bounds> drop)
        {
            if (!SystemInfo.supportsAsyncGPUReadback ||
                source.GetVertexAttributeFormat(VertexAttribute.Position) != VertexAttributeFormat.Float32) return null;
            var streams = new byte[source.vertexBufferCount][];
            for (int i = 0; i < streams.Length; i++)
                if ((streams[i] = Read(source.GetVertexBuffer(i))) == null) return null;
            byte[] indexData = Read(source.GetIndexBuffer());
            if (indexData == null) return null;

            var triangles = new int[source.subMeshCount][];
            bool wide = source.indexFormat == IndexFormat.UInt32;
            for (int s = 0; s < triangles.Length; s++)
            {
                var part = source.GetSubMesh(s);
                if (part.topology != MeshTopology.Triangles) return null;
                triangles[s] = new int[part.indexCount];
                for (int i = 0; i < part.indexCount; i++)
                {
                    int at = part.indexStart + i;
                    triangles[s][i] = part.baseVertex + (wide ? BitConverter.ToInt32(indexData, at * 4) : BitConverter.ToUInt16(indexData, at * 2));
                }
            }

            var points = Positions(source, streams);
            int[] piece = Pieces(points, triangles);
            var bounds = new Dictionary<int, Bounds>();
            for (int s = 0; s < triangles.Length; s++)
                foreach (int v in triangles[s])
                {
                    Bounds b;
                    if (!bounds.TryGetValue(piece[v], out b)) b = new Bounds(points[v], Vector3.zero);
                    b.Encapsulate(points[v]);
                    bounds[piece[v]] = b;
                }
            var dropped = new HashSet<int>();
            foreach (var pair in bounds)
                if (drop(pair.Value)) dropped.Add(pair.Key);
            if (dropped.Count == 0) return null;

            var copy = new Mesh { name = source.name + " (cleared)", indexFormat = source.indexFormat, hideFlags = HideFlags.DontSave };
            copy.SetVertexBufferParams(source.vertexCount, source.GetVertexAttributes());
            for (int i = 0; i < streams.Length; i++)
                copy.SetVertexBufferData(streams[i], 0, 0, streams[i].Length, i, MeshUpdateFlags.DontRecalculateBounds);
            copy.subMeshCount = triangles.Length;
            for (int s = 0; s < triangles.Length; s++)
                copy.SetIndices(Array.FindAll(triangles[s], v => !dropped.Contains(piece[v])), MeshTopology.Triangles, s, false);
            copy.bounds = source.bounds;
            return copy;
        }

        private static byte[] Read(GraphicsBuffer buffer)
        {
            using (buffer)
            {
                var request = AsyncGPUReadback.Request(buffer);
                request.WaitForCompletion();
                return request.hasError ? null : request.GetData<byte>().ToArray();
            }
        }

        private static Vector3[] Positions(Mesh source, byte[][] streams)
        {
            int stream = source.GetVertexAttributeStream(VertexAttribute.Position);
            int stride = source.GetVertexBufferStride(stream), at = source.GetVertexAttributeOffset(VertexAttribute.Position);
            var points = new Vector3[source.vertexCount];
            for (int i = 0; i < points.Length; i++, at += stride)
                points[i] = new Vector3(BitConverter.ToSingle(streams[stream], at),
                    BitConverter.ToSingle(streams[stream], at + 4), BitConverter.ToSingle(streams[stream], at + 8));
            return points;
        }

        /// <summary>For each vertex the number of the piece it belongs to. The mesh splits vertices at
        /// texture seams, so those on one spot (.1 mm) count as one.</summary>
        private static int[] Pieces(Vector3[] points, int[][] triangles)
        {
            var parent = new int[points.Length];
            var spots = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < points.Length; i++)
            {
                var spot = Vector3Int.RoundToInt(points[i] * 10000f);
                int first;
                if (!spots.TryGetValue(spot, out first)) spots[spot] = first = i;
                parent[i] = first;
            }
            foreach (var list in triangles)
                for (int i = 0; i + 2 < list.Length; i += 3)
                {
                    int root = Root(parent, list[i]);
                    parent[Root(parent, list[i + 1])] = root;
                    parent[Root(parent, list[i + 2])] = root;
                }
            for (int i = 0; i < parent.Length; i++) parent[i] = Root(parent, i);
            return parent;
        }

        private static int Root(int[] parent, int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
    }
}
