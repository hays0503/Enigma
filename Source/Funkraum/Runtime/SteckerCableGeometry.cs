using System.Collections.Generic;
using UnityEngine;

namespace UBOAT.Mods.EnigmaM4
{
    internal sealed class SteckerCableGeometry
    {
        internal const float Radius = 0.00105f;
        private readonly List<Vector3> vertices = new List<Vector3>(768);
        private readonly List<Vector3> normals = new List<Vector3>(768);
        private readonly List<Vector2> uv = new List<Vector2>(768);
        private readonly List<int> triangles = new List<int>(3600);

        internal void Clear()
        {
            vertices.Clear();
            normals.Clear();
            uv.Clear();
            triangles.Clear();
        }

        internal void Add(Vector3[] path, int count, int sides)
        {
            int start = vertices.Count;
            Vector3 previousRight = Vector3.zero;
            float distance = 0f;
            for (int ring = 0; ring < count; ring++)
            {
                Vector3 prev = path[Mathf.Max(0, ring - 1)];
                Vector3 next = path[Mathf.Min(count - 1, ring + 1)];
                Vector3 tangent = (next - prev).normalized;
                if (tangent.sqrMagnitude < 0.5f) tangent = Vector3.down;
                if (ring > 0) distance += Vector3.Distance(path[ring], prev);
                Vector3 right = Vector3.ProjectOnPlane(previousRight, tangent);
                if (right.sqrMagnitude < 0.01f)
                    right = Vector3.Cross(tangent, Mathf.Abs(tangent.y) > 0.9f ? Vector3.right : Vector3.up);
                right.Normalize();
                previousRight = right;
                Vector3 up = Vector3.Cross(tangent, right);
                for (int side = 0; side <= sides; side++)
                {
                    float phase = 2f * Mathf.PI * side / sides;
                    Vector3 normal = Mathf.Cos(phase) * right + Mathf.Sin(phase) * up;
                    vertices.Add(path[ring] + Radius * normal);
                    normals.Add(normal);
                    uv.Add(new Vector2((float)side / sides, distance / 0.006f));
                    if (ring == 0 || side == sides) continue;
                    int a = start + (ring - 1) * (sides + 1) + side;
                    int b = a + sides + 1;
                    triangles.Add(a);
                    triangles.Add(a + 1);
                    triangles.Add(b);
                    triangles.Add(a + 1);
                    triangles.Add(b + 1);
                    triangles.Add(b);
                }
            }
        }

        internal void WriteTo(Mesh mesh)
        {
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0, true);
            if (vertices.Count != 0) mesh.RecalculateTangents();
        }
    }
}
