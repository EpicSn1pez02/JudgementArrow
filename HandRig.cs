using System.Collections.Generic;
using UnityEngine;

namespace JudgementArrow
{
    /// <summary>
    /// The giant hand, built in code from rounded pieces: a forearm in a flowing sleeve, a palm, four fingers of three
    /// joints each, and a thumb. Every joint is its own transform, so the fingers can curl and spread.
    ///
    /// Rig space (before <see cref="Root"/>'s own rotation): the forearm runs up +Y from the wrist at the origin; with no
    /// wrist bend the hand hangs down -Y, palm facing +Z, thumb on +X. Curling bends fingertips toward the palm (+Z).
    /// Sizes are in metres: the palm is about 5.6 m long, the middle finger 5.6 m.
    /// </summary>
    internal sealed class HandRig : IGodHand
    {
        public Transform Root { get; }     // the wrist; rotate/position this
        public Transform Hand { get; }     // bends at the wrist (about X)
        public Vector3 PalmCentreLocal => new Vector3(0f, -PalmLength / 2f, 0f);

        private const float PalmLength = 5.6f, PalmWidth = 5.4f, PalmThick = 1.9f;
        private readonly List<Transform[]> fingers = new List<Transform[]>();
        private readonly float[] fingerFan = { 7f, 2.5f, -2.5f, -8f };   // index (thumb side) .. pinky
        private Transform[] thumb;
        private readonly Material skin, sleeve;

        private static readonly Color Skin = new Color(1f, 0.88f, 0.66f);
        private static readonly Color Cloth = new Color(0.97f, 0.96f, 1f);

        public HandRig(Transform parent)
        {
            skin = FxAssets.Solid(Color.white);
            sleeve = FxAssets.Solid(Color.white, zWrite: false, queue: 2990);

            Root = new GameObject("Hand Rig").transform;
            Root.SetParent(parent, false);

            // forearm and sleeve, going up into the clouds
            Piece("Wrist", Root, Ellipsoid(2.35f, 1.9f, 1.6f, 0.75f), Vector3.zero, skin, Skin);
            Mesh forearmMesh = Tube(2.2f, 2.9f, 34f, invert: true);
            Piece("Forearm", Root, forearmMesh, Vector3.zero, skin, Skin);
            FadeTop(forearmMesh, 16f, 30f);
            Mesh sleeveMesh = Tube(3.6f, 6.6f, 30f, invert: true, cap: false);
            Piece("Sleeve", Root, sleeveMesh, new Vector3(0f, 8f, 0f), sleeve, Cloth);
            FadeTop(sleeveMesh, 14f, 30f);

            Hand = new GameObject("Hand").transform;
            Hand.SetParent(Root, false);
            Piece("Palm", Hand, Ellipsoid(PalmWidth / 2f, PalmLength / 2f, PalmThick / 2f, 0.55f), PalmCentreLocal, skin, Skin);

            // fingers: x across the knuckles, length, radius
            float[] xs = { 1.95f, 0.65f, -0.65f, -1.95f };
            float[] lengths = { 5.0f, 5.6f, 5.2f, 4.0f };
            float[] radii = { 0.64f, 0.68f, 0.62f, 0.52f };
            for (int f = 0; f < 4; f++)
            {
                var joints = new Transform[3];
                Transform parentJoint = Hand;
                Vector3 at = new Vector3(xs[f], -PalmLength + 0.35f, 0f);
                float[] split = { 0.44f, 0.31f, 0.25f };
                float r = radii[f];
                for (int j = 0; j < 3; j++)
                {
                    float len = lengths[f] * split[j];
                    var joint = new GameObject($"Finger {f} Joint {j}").transform;
                    joint.SetParent(parentJoint, false);
                    joint.localPosition = at;
                    float rEnd = r * (j == 2 ? 0.78f : 0.92f);
                    Piece("Bone", joint, Tube(r, rEnd, len), Vector3.zero, skin, Skin);
                    joints[j] = joint;
                    parentJoint = joint;
                    at = new Vector3(0f, -len, 0f);
                    r = rEnd;
                }
                fingers.Add(joints);
            }

            // thumb: from the palm's side, angled out and toward the palm face
            thumb = new Transform[3];
            Transform tp = Hand;
            Vector3 tAt = new Vector3(2.3f, -1.3f, 0.45f);
            float[] tLen = { 2.3f, 1.9f, 1.6f };
            float tr = 0.9f;
            for (int j = 0; j < 3; j++)
            {
                var joint = new GameObject($"Thumb Joint {j}").transform;
                joint.SetParent(tp, false);
                joint.localPosition = tAt;
                float rEnd = tr * (j == 2 ? 0.8f : 0.9f);
                Piece("Bone", joint, Tube(tr, rEnd, tLen[j]), Vector3.zero, skin, Skin);
                thumb[j] = joint;
                tp = joint;
                tAt = new Vector3(0f, -tLen[j], 0f);
                tr = rEnd;
            }
            Pose(0.5f, 0f, 0f);
        }

        /// <summary>
        /// curl 0 = straight .. 1 = loosely clenched; spread 0 = together .. 1 = splayed; bend = wrist bend in degrees
        /// (positive turns the palm toward -Y when the rig hangs straight).
        /// </summary>
        private float point, fist;

        public void Gesture(float pointing, float clenched)
        {
            point = Mathf.Clamp01(pointing);
            fist = Mathf.Clamp01(clenched);
        }

        public bool TryPoint(int which, out Vector3 world)
        {
            if (which <= 0) { world = Hand.TransformPoint(PalmCentreLocal); return true; }
            Transform end = which == 1 ? thumb[2] : which - 2 < fingers.Count ? fingers[which - 2][2] : null;
            world = end != null ? end.TransformPoint(new Vector3(0f, -1.3f, 0f)) : Hand.TransformPoint(PalmCentreLocal);
            return end != null;
        }

        public bool TryFingertip(out Vector3 world)
        {
            Transform tip = fingers.Count > 0 ? fingers[0][2] : null;
            world = tip != null ? tip.TransformPoint(new Vector3(0f, -1.3f, 0f)) : Vector3.zero;
            return tip != null;
        }

        public void Pose(float curl, float spread, float bend)
        {
            Hand.localRotation = Quaternion.Euler(bend, 0f, 0f);
            for (int f = 0; f < fingers.Count; f++)
            {
                Transform[] j = fingers[f];
                float fan = fingerFan[f] * (1f + spread * 2.4f) * (1f - Mathf.Max(point, fist));
                // knuckle curls least for the index, most for the pinky; tips follow
                float c = curl * (1f + f * 0.08f);
                // pointing: the index straightens, the others clench; a fist clenches all of them
                float clench = f == 0 ? fist : Mathf.Max(point, fist);
                c = Mathf.Lerp(c, 1.9f, clench);
                if (f == 0) c *= 1f - point * (1f - fist);
                j[0].localRotation = Quaternion.Euler(-28f * c, 0f, fan);
                j[1].localRotation = Quaternion.Euler(-55f * c, 0f, 0f);
                j[2].localRotation = Quaternion.Euler(-40f * c, 0f, 0f);
            }
            // thumb swings out with the spread and tucks in with the curl
            float tc = Mathf.Lerp(curl, 1.6f, Mathf.Max(point, fist));
            curl = tc;
            thumb[0].localRotation = Quaternion.Euler(-20f - 25f * curl, -15f, 38f + 22f * spread * (1f - Mathf.Max(point, fist)));
            thumb[1].localRotation = Quaternion.Euler(-18f * curl, 0f, -6f);
            thumb[2].localRotation = Quaternion.Euler(-25f * curl, 0f, 0f);
        }

        public void SetAlpha(float a)
        {
            FxAssets.Fade(skin, a);
            FxAssets.Fade(sleeve, a * 0.92f, canWriteDepth: false);
        }

        // =====================================================================================
        //  Mesh building
        // =====================================================================================

        private static void Piece(string name, Transform parent, Mesh mesh, Vector3 at, Material mat, Color tint)
        {
            Shade(mesh, tint);
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        /// <summary>
        /// Light baked into the vertex colours (the shader is unlit): bright from above and in front, never dark, with a
        /// warm glow so it reads as made of light.
        /// </summary>
        internal static void Shade(Mesh mesh, Color tint)
        {
            Vector3 light = new Vector3(0.35f, 0.75f, 0.55f).normalized;
            Vector3[] n = mesh.normals;
            var c = new Color[n.Length];
            for (int i = 0; i < n.Length; i++)
            {
                float d = Vector3.Dot(n[i], light);
                float lit = 0.62f + 0.38f * Mathf.Clamp01(d) + 0.08f * Mathf.Clamp01(-d);
                c[i] = new Color(Mathf.Min(1f, tint.r * lit + 0.06f), Mathf.Min(1f, tint.g * lit + 0.05f), Mathf.Min(1f, tint.b * lit + 0.03f), 1f);
            }
            mesh.colors = c;
        }

        /// <summary>Fades a mesh's vertex alpha from 1 at local height <paramref name="from"/> to 0 at <paramref name="to"/> (so a sleeve melts into the clouds).</summary>
        internal static void FadeTop(Mesh mesh, float from, float to)
        {
            Vector3[] v = mesh.vertices;
            Color[] c = mesh.colors;
            if (c == null || c.Length != v.Length) { c = new Color[v.Length]; for (int i = 0; i < c.Length; i++) c[i] = Color.white; }
            for (int i = 0; i < v.Length; i++) c[i].a *= 1f - Mathf.Clamp01((v[i].y - from) / Mathf.Max(0.01f, to - from));
            mesh.colors = c;
        }

        /// <summary>
        /// A tapered tube with rounded ends, from the origin down -Y (or up +Y with <paramref name="invert"/>),
        /// radius r0 at the start and r1 at the far end.
        /// </summary>
        internal static Mesh Tube(float r0, float r1, float length, bool invert = false, bool cap = true)
        {
            const int around = 18, along = 8, capRings = 5;
            var v = new List<Vector3>();
            var nrm = new List<Vector3>();
            var tri = new List<int>();
            float dir = invert ? 1f : -1f;

            // rings: start cap (hemisphere) -> body -> end cap
            var rings = new List<KeyValuePair<float, float>>();   // (y along, radius)
            var normY = new List<float>();
            if (cap)
                for (int i = 0; i < capRings; i++)
                {
                    float a = Mathf.PI / 2f * (1f - (float)i / capRings);   // 90deg (pole) .. near 0
                    rings.Add(new KeyValuePair<float, float>(-Mathf.Sin(a) * r0, Mathf.Cos(a) * r0));
                    normY.Add(-Mathf.Sin(a));
                }
            float slope = (r0 - r1) / length;
            for (int i = 0; i <= along; i++)
            {
                float t = (float)i / along;
                rings.Add(new KeyValuePair<float, float>(t * length, Mathf.Lerp(r0, r1, t)));
                normY.Add(slope);
            }
            if (cap)
                for (int i = 1; i <= capRings; i++)
                {
                    float a = Mathf.PI / 2f * i / capRings;
                    rings.Add(new KeyValuePair<float, float>(length + Mathf.Sin(a) * r1, Mathf.Cos(a) * r1 + 0.0001f));
                    normY.Add(Mathf.Sin(a));
                }

            for (int ri = 0; ri < rings.Count; ri++)
            {
                float y = rings[ri].Key, rad = rings[ri].Value;
                for (int k = 0; k <= around; k++)
                {
                    float a = k * Mathf.PI * 2f / around;
                    Vector3 radial = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    v.Add(radial * rad + Vector3.up * (y * dir));
                    nrm.Add((radial * Mathf.Sqrt(Mathf.Max(0f, 1f - normY[ri] * normY[ri])) + Vector3.up * (normY[ri] * dir)).normalized);
                }
            }
            int row = around + 1;
            for (int ri = 0; ri < rings.Count - 1; ri++)
                for (int k = 0; k < around; k++)
                {
                    int a = ri * row + k, b = a + 1, c = a + row, d = c + 1;
                    if (invert) { tri.Add(a); tri.Add(c); tri.Add(b); tri.Add(b); tri.Add(c); tri.Add(d); }
                    else { tri.Add(a); tri.Add(b); tri.Add(c); tri.Add(b); tri.Add(d); tri.Add(c); }
                }
            var m = new Mesh { name = "Judgement Tube" };
            m.SetVertices(v);
            m.SetNormals(nrm);
            m.SetTriangles(tri, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// A rounded box ("superellipsoid") with half-sizes a, b, c; <paramref name="e"/> 1 is an ellipsoid, smaller is boxier.
        /// </summary>
        private static Mesh Ellipsoid(float a, float b, float c, float e)
        {
            const int lat = 16, lon = 24;
            var v = new List<Vector3>();
            var nrm = new List<Vector3>();
            var tri = new List<int>();
            for (int i = 0; i <= lat; i++)
            {
                float th = -Mathf.PI / 2f + Mathf.PI * i / lat;
                for (int j = 0; j <= lon; j++)
                {
                    float ph = Mathf.PI * 2f * j / lon;
                    float x = a * SPow(Mathf.Cos(th), e) * SPow(Mathf.Cos(ph), e);
                    float y = b * SPow(Mathf.Sin(th), e);
                    float z = c * SPow(Mathf.Cos(th), e) * SPow(Mathf.Sin(ph), e);
                    v.Add(new Vector3(x, y, z));
                    // normal of the matching ellipsoid: good enough for baked light
                    nrm.Add(new Vector3(x / (a * a), y / (b * b), z / (c * c)).normalized);
                }
            }
            int row = lon + 1;
            for (int i = 0; i < lat; i++)
                for (int j = 0; j < lon; j++)
                {
                    int p = i * row + j, q = p + 1, s = p + row, t = s + 1;
                    tri.Add(p); tri.Add(s); tri.Add(q);
                    tri.Add(q); tri.Add(s); tri.Add(t);
                }
            var m = new Mesh { name = "Judgement Rounded" };
            m.SetVertices(v);
            m.SetNormals(nrm);
            m.SetTriangles(tri, 0);
            m.RecalculateBounds();
            return m;
        }

        private static float SPow(float v, float e) => Mathf.Sign(v) * Mathf.Pow(Mathf.Abs(v), e);
    }
}
