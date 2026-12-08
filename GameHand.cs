using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace JudgementArrow
{
    /// <summary>What the storm's hand rig must offer, whether it's the game's own hand or the built-in fallback.</summary>
    internal interface IGodHand
    {
        Transform Root { get; }      // the wrist; the forearm runs up +Y from here
        Transform Hand { get; }      // bends at the wrist; hangs down -Y, palm facing +Z
        Vector3 PalmCentreLocal { get; }
        void Pose(float curl, float spread, float bend);
        /// <summary>point 0..1 = index out, the rest curled; fist 0..1 = every finger clenched (wins over point).</summary>
        void Gesture(float point, float fist);
        /// <summary>The index fingertip in the world, if this hand knows where it is.</summary>
        bool TryFingertip(out Vector3 world);
        /// <summary>A point of the hand in the world: 0 = palm centre, 1 thumb tip, 2 index, 3 middle, 4 ring, 5 little.</summary>
        bool TryPoint(int which, out Vector3 world);
        void SetAlpha(float a);
    }

    /// <summary>
    /// The game's own hand, scaled up to the size of the sky. Cut out of the local player's character mesh (client) by
    /// which bone each vertex belongs to: the hand and fingers, plus the forearm. When the mesh can be read, the hand
    /// comes out in its rest pose (an open hand). Otherwise it's baked as posed at a calm moment (nothing held).
    /// It keeps the character's own material and skin colour (or a golden glow with HandLook = glow).
    /// The cut-out is made once and reused by every storm.
    /// </summary>
    internal sealed class GameHand : IGodHand
    {
        private sealed class Shape
        {
            public Mesh Hand, Forearm;
            public Material[] Materials;
            public MaterialPropertyBlock Block;
            public float HandLength, ForearmLength, ForearmRadius;
            // gestures (only when the mesh could be read): the hand's vertices pointing and clenched, same order as Hand
            public Vector3[] OpenV, PointV, FistV;
            public int TipIndex = -1;   // the index fingertip's vertex
            public int[] Tips;          // each finger's tip vertex: thumb, index, middle, ring, little (-1 unknown)
        }

        private const float TargetLength = 12f;   // wrist to fingertip in the sky, metres
        private static Shape shape;
        private static float nextTry;
        private static int tries;
        private static bool loggedRenderers;

        public Transform Root { get; }
        public Transform Hand { get; }
        public Vector3 PalmCentreLocal { get; }
        private readonly Material sleeve;
        private readonly Material[] glow;
        private readonly Mesh posed;       // this storm's own copy of the hand mesh, bent into gestures
        private readonly Vector3[] blend;
        private float lastPoint = -1f, lastFist = -1f;

        public static bool Ready => shape != null;

        private GameHand(Transform parent)
        {
            Root = new GameObject("Game Hand Rig").transform;
            Root.SetParent(parent, false);
            Hand = new GameObject("Hand").transform;
            Hand.SetParent(Root, false);
            PalmCentreLocal = new Vector3(0f, -shape.HandLength * 0.3f, 0f);

            bool glowLook = string.Equals(Core.HandLook.Value?.Trim(), "glow", StringComparison.OrdinalIgnoreCase);
            if (glowLook)
            {
                glow = new[] { FxAssets.Solid(Color.white) };
                Piece("Hand", Hand, shape.Hand, Repeat(glow[0], shape.Hand.subMeshCount), null);
                if (shape.Forearm != null) Piece("Forearm", Root, shape.Forearm, Repeat(glow[0], shape.Forearm.subMeshCount), null);
            }
            else
            {
                Piece("Hand", Hand, shape.Hand, shape.Materials, shape.Block);
            }
            if (shape.PointV != null)
            {
                posed = UnityEngine.Object.Instantiate(shape.Hand);
                posed.name = "Judgement Hand (posed)";
                posed.MarkDynamic();
                blend = new Vector3[shape.OpenV.Length];
                Hand.GetChild(0).GetComponent<MeshFilter>().sharedMesh = posed;
            }
            if (!glowLook)
            {
                if (shape.Forearm != null) Piece("Forearm", Root, shape.Forearm, shape.Materials, shape.Block);
            }

            // A long white sleeve from the forearm up into the clouds, fading out so it never ends in mid-air.
            float r0 = Mathf.Max(0.6f, shape.ForearmRadius * 1.45f);
            float start = shape.Forearm != null ? shape.ForearmLength * 0.55f : -0.3f;   // no forearm: the sleeve covers the wrist
            Mesh tube = HandRig.Tube(r0, r0 * 1.9f, 30f, invert: true, cap: false);
            HandRig.Shade(tube, new Color(0.97f, 0.96f, 1f));
            HandRig.FadeTop(tube, 8f, 22f);
            // drawn before the clouds and without depth, so the cloud puffs paint over it instead of being cut by it
            sleeve = FxAssets.Solid(Color.white, zWrite: false, queue: 2990);
            Piece("Sleeve", Root, tube, new[] { sleeve }, null).transform.localPosition = new Vector3(0f, start, 0f);
        }

        /// <summary>The game's hand, if it has been cut out; otherwise null (use the built-in hand).</summary>
        public static GameHand Create(Transform parent)
        {
            if (string.Equals(Core.HandLook.Value?.Trim(), "built-in", StringComparison.OrdinalIgnoreCase)) return null;
            if (shape == null) TryCapture(force: true);
            return shape != null ? new GameHand(parent) : null;
        }

        public void Pose(float curl, float spread, float bend) => Hand.localRotation = Quaternion.Euler(bend, 0f, 0f);

        /// <summary>Frees this storm's copies (the posed mesh and its materials); the shared cut-out stays.</summary>
        public void Dispose()
        {
            if (posed != null) UnityEngine.Object.Destroy(posed);
            if (sleeve != null) UnityEngine.Object.Destroy(sleeve);
            if (glow != null) foreach (Material m in glow) if (m != null) UnityEngine.Object.Destroy(m);
        }

        public void Gesture(float point, float fist)
        {
            if (posed == null) return;
            point = Mathf.Clamp01(point);
            fist = Mathf.Clamp01(fist);
            if (Mathf.Abs(point - lastPoint) < 0.004f && Mathf.Abs(fist - lastFist) < 0.004f) return;
            lastPoint = point;
            lastFist = fist;
            Vector3[] o = shape.OpenV, p = shape.PointV, f = shape.FistV;
            for (int i = 0; i < blend.Length; i++)
                blend[i] = Vector3.Lerp(Vector3.Lerp(o[i], p[i], point), f[i], fist);
            posed.vertices = blend;
            posed.RecalculateBounds();
        }

        public bool TryPoint(int which, out Vector3 world)
        {
            if (which <= 0) { world = Hand.TransformPoint(PalmCentreLocal); return true; }
            int[] tips = shape.Tips;
            int v = tips != null && which - 1 < tips.Length ? tips[which - 1] : -1;
            if (v < 0) { world = Hand.TransformPoint(PalmCentreLocal); return false; }
            Vector3 local = posed != null && lastPoint >= 0f ? blend[v] : shape.OpenV[v];
            world = Hand.TransformPoint(local);
            return true;
        }

        public bool TryFingertip(out Vector3 world)
        {
            world = Vector3.zero;
            if (shape.TipIndex < 0) return false;
            Vector3 local = posed != null ? blend[shape.TipIndex] : shape.OpenV[shape.TipIndex];
            if (posed != null && lastPoint < 0f) local = shape.OpenV[shape.TipIndex];
            world = Hand.TransformPoint(local);
            return true;
        }

        public void SetAlpha(float a)
        {
            // The game's own material can't fade (the hand comes and goes inside the clouds); the sleeve and glow can.
            FxAssets.Fade(sleeve, a, canWriteDepth: false);
            if (glow != null) foreach (Material m in glow) FxAssets.Fade(m, a);
        }

        private static Material[] Repeat(Material m, int n) => Enumerable.Repeat(m, Mathf.Max(1, n)).ToArray();

        private static GameObject Piece(string name, Transform parent, Mesh mesh, Material[] mats, MaterialPropertyBlock block)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = mats;
            if (block != null) r.SetPropertyBlock(block);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go;
        }

        // =====================================================================================
        //  Cutting the hand out of the character
        // =====================================================================================

        /// <summary>Client: tries every few seconds (and right before a storm) until the hand is cut out.</summary>
        public static void TryCapture(bool force = false)
        {
            if (shape != null || ApplicationManager.IsHeadless) return;
            if (!force && (Time.unscaledTime < nextTry || tries >= 20)) return;
            nextTry = Time.unscaledTime + 3f;
            tries++;
            try
            {
                PlayerController pc = Player.Current?.PlayerController;
                if (pc == null) return;
                var candidates = pc.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(r => r != null && r.sharedMesh != null && r.bones != null).ToList();
                if (!loggedRenderers)
                {
                    loggedRenderers = true;
                    Core.Log.Msg($"Looking for the game's hand in {candidates.Count} skinned mesh(es): " + string.Join("; ", candidates.Select(Describe).ToArray()));
                }
                bool calm = !pc.GetComponentsInChildren<Interactor>(true).Any(i => i != null && i.IsInteracting);
                // Best: the character's own hand mesh (ATT's hands are separate meshes, e.g. hand_M_01), the right one first.
                foreach (SkinnedMeshRenderer r in candidates
                    .Where(r => IsHandMesh(r))
                    .OrderBy(r => IsLeft(r.name) || IsLeft(r.sharedMesh.name) ? 1 : 0)
                    .ThenByDescending(r => r.sharedMesh.vertexCount))
                {
                    Transform wrist = TopBone(r);
                    if (wrist == null) continue;
                    Shape s = Cut(r, wrist, calm || force, wholeMesh: true, left: IsLeft(r.name) || IsLeft(r.sharedMesh.name));
                    if (s != null) { shape = s; return; }
                }
                // Otherwise a body mesh with a hand bone that has finger bones below it.
                foreach (var pick in candidates.Select(r => new { R = r, Hand = FindHandBone(r.bones) })
                                               .Where(x => x.Hand != null)
                                               .OrderByDescending(x => Below(x.Hand, x.R.bones).Count))
                {
                    Shape s = Cut(pick.R, pick.Hand, calm || force, wholeMesh: false, left: LeftSide.IsMatch(pick.Hand.name) && !RightSide.IsMatch(pick.Hand.name));
                    if (s != null) { shape = s; return; }
                }
                if (tries == 1) Core.Log.Warning("No hand bone found on your character yet; will keep looking.");
            }
            catch (Exception e)
            {
                Core.Log.Warning("Couldn't cut the game's hand out (using the built-in hand): " + e);
                tries = 99;
            }
        }

        private static string Describe(SkinnedMeshRenderer r)
        {
            var hands = r.bones.Where(b => b != null && b.name.IndexOf("hand", StringComparison.OrdinalIgnoreCase) >= 0).Select(b => b.name).Take(6);
            return $"{r.name} (mesh {r.sharedMesh.name}, {r.sharedMesh.vertexCount} verts, readable {r.sharedMesh.isReadable}, {r.bones.Length} bones, hand bones: {string.Join(",", hands.ToArray())})";
        }

        private static readonly Regex FingerWord = new Regex("thumb|index|middle|ring|pinky|little|finger|ik|target|grip|attach|twist|end|nub|socket", RegexOptions.IgnoreCase);
        private static readonly Regex RightSide = new Regex(@"(^|[^a-z])(r|right)([^a-z]|$)|right|_r$|\.r$", RegexOptions.IgnoreCase);
        private static readonly Regex LeftSide = new Regex(@"(^|[^a-z])(l|left)([^a-z]|$)|left|_l$|\.l$", RegexOptions.IgnoreCase);

        private static bool IsHandMesh(SkinnedMeshRenderer r) =>
            (r.name.IndexOf("hand", StringComparison.OrdinalIgnoreCase) >= 0 || r.sharedMesh.name.IndexOf("hand", StringComparison.OrdinalIgnoreCase) >= 0)
            && r.bones.Length >= 6 && r.sharedMesh.vertexCount >= 200;

        private static bool IsLeft(string name) => LeftSide.IsMatch(name ?? "") && !RightSide.IsMatch(name ?? "");

        /// <summary>The wrist of a hand mesh: its root bone, else the bone whose parent isn't one of its bones.</summary>
        private static Transform TopBone(SkinnedMeshRenderer r)
        {
            Transform[] bones = r.bones;
            if (r.rootBone != null && Array.IndexOf(bones, r.rootBone) >= 0) return r.rootBone;
            return bones.Where(b => b != null && (b.parent == null || Array.IndexOf(bones, b.parent) < 0))
                        .OrderByDescending(b => Below(b, bones).Count).FirstOrDefault();
        }

        /// <summary>A bone called "...hand..." (not a finger) with bones below it; the right hand if there's a choice.</summary>
        private static Transform FindHandBone(Transform[] bones)
        {
            var hands = bones.Where(b => b != null && b.name.IndexOf("hand", StringComparison.OrdinalIgnoreCase) >= 0 && !FingerWord.IsMatch(b.name) && Below(b, bones).Count >= 3).ToList();
            return hands.OrderByDescending(b => RightSide.IsMatch(b.name) && !LeftSide.IsMatch(b.name) ? 1 : 0).ThenByDescending(b => Below(b, bones).Count).FirstOrDefault();
        }

        /// <summary>The bones (in the mesh's list) that are <paramref name="root"/> or below it.</summary>
        private static HashSet<int> Below(Transform root, Transform[] bones)
        {
            var set = new HashSet<int>();
            for (int i = 0; i < bones.Length; i++)
                if (bones[i] != null && (bones[i] == root || bones[i].IsChildOf(root))) set.Add(i);
            return set;
        }

        private static Shape Cut(SkinnedMeshRenderer smr, Transform handBone, bool calm, bool wholeMesh, bool left)
        {
            Transform[] bones = smr.bones;
            Mesh src = smr.sharedMesh;
            HashSet<int> handSet = wholeMesh ? new HashSet<int>(Enumerable.Range(0, bones.Length)) : Below(handBone, bones);
            int forearm = !wholeMesh && handBone.parent != null ? Array.IndexOf(bones, handBone.parent) : -1;
            if (Core.HandFlip.Value) left = !left;
            if (Core.Verbose.Value)
                Core.Log.Msg($"Hand bones of {smr.name}: " + string.Join(", ", bones.Select(b => b != null ? b.name : "-").ToArray()) + $" (wrist: {handBone.name}).");

            Vector3[] pos, nrm;
            Vector2[] uv;
            int[] owner;                       // which bone each vertex belongs to
            Vector3[] bonePos = new Vector3[bones.Length];
            string how;

            if (src.isReadable && src.bindposes.Length == bones.Length)
            {
                // Rest pose: the mesh as modelled, bones where the bind poses put them.
                how = "rest pose";
                pos = src.vertices;
                nrm = src.normals;
                uv = src.uv;
                BoneWeight[] w = src.boneWeights;
                if (w.Length != pos.Length) return null;
                owner = w.Select(Dominant).ToArray();
                Matrix4x4[] bind = src.bindposes;
                for (int i = 0; i < bones.Length; i++) bonePos[i] = bind[i].inverse.MultiplyPoint3x4(Vector3.zero);
            }
            else
            {
                // The mesh can't be read: bake it as it's posed right now, and give each vertex to the nearest bone.
                if (!calm) return null;   // wait for empty hands, so it isn't gripping something
                how = "baked as posed";
                var baked = new Mesh();
                smr.BakeMesh(baked);
                Matrix4x4 toWorld = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                pos = baked.vertices.Select(v => toWorld.MultiplyPoint3x4(v)).ToArray();
                nrm = baked.normals.Select(n => toWorld.MultiplyVector(n)).ToArray();
                uv = baked.uv;
                for (int i = 0; i < bones.Length; i++) bonePos[i] = bones[i] != null ? bones[i].position : Vector3.zero;
                owner = NearestBones(pos, bones, bonePos);
                src = baked;
            }
            if (pos.Length == 0) return null;
            if (nrm == null || nrm.Length != pos.Length) nrm = new Vector3[pos.Length];
            if (uv == null || uv.Length != pos.Length) uv = new Vector2[pos.Length];

            int hb = Array.IndexOf(bones, handBone);
            Vector3 wrist = bonePos[hb];
            var handVerts = Enumerable.Range(0, pos.Length).Where(i => wholeMesh || handSet.Contains(owner[i])).ToList();
            var armVerts = forearm >= 0 ? Enumerable.Range(0, pos.Length).Where(i => owner[i] == forearm).ToList() : new List<int>();
            if (handVerts.Count < 30)
            {
                Core.Log.Warning($"Only {handVerts.Count} vertices belong to {handBone.name} in {smr.name}; not using it.");
                return null;
            }

            // The hand's own directions: fingers point from the wrist toward the middle of the hand; the thumb sets the side.
            Vector3 mean = Vector3.zero;
            foreach (int i in handVerts) mean += pos[i];
            mean /= handVerts.Count;
            Vector3 f = (mean - wrist).normalized;
            Vector3 thumb = ThumbPoint(bones, bonePos, handSet, hb, wrist, f) - wrist;
            Vector3 t = (thumb - f * Vector3.Dot(thumb, f)).normalized;
            Vector3 palm = Vector3.Cross(f, t) * (left ? -1f : 1f);
            Quaternion toHand = Quaternion.Inverse(Quaternion.LookRotation(palm, -f));   // fingers -> -Y, palm -> +Z

            float length = handVerts.Max(i => Vector3.Dot(pos[i] - wrist, f));
            if (length < 0.02f) return null;
            float scale = TargetLength / length;

            Quaternion toArm = Quaternion.identity;
            float armLen = 0f, armRadius = 0f;
            if (armVerts.Count > 0)
            {
                Vector3 a = (bonePos[forearm] - wrist).normalized;   // toward the elbow
                Vector3 p2 = (palm - a * Vector3.Dot(palm, a)).normalized;
                toArm = Quaternion.Inverse(Quaternion.LookRotation(p2, a));           // elbow -> +Y
                foreach (int i in armVerts)
                {
                    Vector3 d = pos[i] - wrist;
                    float along = Vector3.Dot(d, a);
                    armLen = Mathf.Max(armLen, along);
                    armRadius = Mathf.Max(armRadius, (d - a * along).magnitude);
                }
            }

            if (armVerts.Count == 0)
            {
                // No forearm: size the sleeve from how wide the hand is near the wrist.
                foreach (int i in handVerts)
                {
                    Vector3 d = pos[i] - wrist;
                    float along = Vector3.Dot(d, f);
                    if (along < length * 0.2f) armRadius = Mathf.Max(armRadius, (d - f * along).magnitude);
                }
            }

            var handSetV = new HashSet<int>(handVerts);
            var armSetV = new HashSet<int>(armVerts);
            Mesh handMesh = Build("Judgement Game Hand", src, pos, nrm, uv, wrist, toHand, scale, tri => tri.Count(handSetV.Contains) >= 2 && tri.All(v => handSetV.Contains(v) || armSetV.Contains(v)), out List<int> order);
            Mesh armMesh = armVerts.Count > 0
                ? Build("Judgement Game Forearm", src, pos, nrm, uv, wrist, toArm, scale, tri => tri.Count(handSetV.Contains) < 2 && tri.All(v => handSetV.Contains(v) || armSetV.Contains(v)))
                : null;
            if (handMesh == null) return null;
            if (string.Equals(Core.HandLook.Value?.Trim(), "glow", StringComparison.OrdinalIgnoreCase))
            {
                HandRig.Shade(handMesh, new Color(1f, 0.88f, 0.66f));
                if (armMesh != null) HandRig.Shade(armMesh, new Color(1f, 0.88f, 0.66f));
            }

            // Gestures: bend the fingers at their own joints (rest pose only: needs the bone weights).
            Vector3[] openV = null, pointV = null, fistV = null;
            int tip = -1;
            int[] tips = null;
            if (handMesh != null && how == "rest pose" && wholeMesh)
            {
                try
                {
                    BoneWeight[] weights = src.boneWeights;
                    Vector3[] pointPos = PoseFingers(bones, bonePos, weights, pos, palm, pointing: true);
                    Vector3[] fistPos = PoseFingers(bones, bonePos, weights, pos, palm, pointing: false);
                    if (pointPos != null && fistPos != null)
                    {
                        openV = order.Select(i => toHand * (pos[i] - wrist) * scale).ToArray();
                        pointV = order.Select(i => toHand * (pointPos[i] - wrist) * scale).ToArray();
                        fistV = order.Select(i => toHand * (fistPos[i] - wrist) * scale).ToArray();
                        // each fingertip: that finger's vertex furthest from the wrist
                        tips = new int[5];
                        var best = new float[5];
                        for (int q = 0; q < 5; q++) { tips[q] = -1; best[q] = float.MinValue; }
                        for (int k = 0; k < order.Count; k++)
                        {
                            int b = owner[order[k]];
                            int fi = b >= 0 ? FingerOf(bones[b]) : -1;
                            if (fi < 0) continue;
                            float d = (pos[order[k]] - wrist).sqrMagnitude;
                            if (d > best[fi]) { best[fi] = d; tips[fi] = k; }
                        }
                        tip = tips[1];
                    }
                }
                catch (Exception e)
                {
                    Core.Log.Warning("Couldn't bend the game hand's fingers (it stays open): " + e.Message);
                    openV = pointV = fistV = null;
                    tip = -1;
                    tips = null;
                }
            }
            if (Core.Verbose.Value) Core.Log.Msg(pointV != null ? $"The hand can point and make a fist (fingertip vertex {tip})." : "The hand can't bend its fingers; it stays open.");

            var block = new MaterialPropertyBlock();
            smr.GetPropertyBlock(block);
            Core.Log.Msg($"Using the game's hand for the storm: {handBone.name} from {smr.name} ({how}, {(left ? "left" : "right")} hand, " +
                         $"{handVerts.Count} hand + {armVerts.Count} forearm vertices, {length * 100f:0} cm long, scaled x{scale:0}).");
            return new Shape
            {
                Hand = handMesh,
                Forearm = armMesh,
                Materials = smr.sharedMaterials,
                Block = block.isEmpty ? null : block,
                HandLength = TargetLength,
                ForearmLength = armLen * scale,
                ForearmRadius = armRadius * scale,
                OpenV = pointV != null ? openV : null,
                PointV = pointV,
                FistV = pointV != null ? fistV : null,
                TipIndex = tip,
                Tips = pointV != null ? tips : null,
            };
        }

        /// <summary>0 thumb, 1 index, 2 middle, 3 ring, 4 little, -1 not a finger.</summary>
        private static int FingerOf(Transform bone)
        {
            if (bone == null) return -1;
            string n = bone.name.ToLowerInvariant();
            if (n.Contains("thumb")) return 0;
            if (n.Contains("index") || n.Contains("point")) return 1;
            if (n.Contains("middle")) return 2;
            if (n.Contains("ring")) return 3;
            if (n.Contains("little") || n.Contains("pinky")) return 4;
            return -1;
        }

        /// <summary>
        /// The mesh with its fingers bent (in the mesh's own space): pointing (index straight, the rest and the thumb
        /// folded in) or a fist. Each finger joint turns toward the palm about its own pivot, children carried along,
        /// and every vertex follows its bones by their weights, as the game itself would skin it.
        /// </summary>
        private static Vector3[] PoseFingers(Transform[] bones, Vector3[] bonePos, BoneWeight[] weights, Vector3[] pos, Vector3 palm, bool pointing)
        {
            int n = bones.Length;
            var finger = new int[n];
            var depth = new int[n];        // 0 = the finger's first bone (Root / metacarpal)
            var parent = new int[n];
            for (int i = 0; i < n; i++)
            {
                finger[i] = FingerOf(bones[i]);
                parent[i] = -1;
                for (Transform t = bones[i] != null ? bones[i].parent : null; t != null; t = t.parent)
                {
                    int j = Array.IndexOf(bones, t);
                    if (j >= 0) { parent[i] = j; break; }
                }
            }
            if (!finger.Contains(1)) return null;   // no index finger: can't point
            for (int i = 0; i < n; i++)
            {
                int d = 0;
                for (int p = parent[i]; p >= 0 && finger[p] == finger[i] && finger[i] >= 0; p = parent[p]) d++;
                depth[i] = d;
            }
            // each finger's direction (first bone to its furthest bone), for the axis it curls about
            var dirOf = new Vector3[5];
            for (int fi = 0; fi < 5; fi++)
            {
                int first = -1, last = -1;
                for (int i = 0; i < n; i++)
                {
                    if (finger[i] != fi) continue;
                    if (first < 0 || depth[i] < depth[first]) first = i;
                    if (last < 0 || depth[i] > depth[last]) last = i;
                }
                dirOf[fi] = first >= 0 && last >= 0 && first != last ? (bonePos[last] - bonePos[first]).normalized : Vector3.zero;
            }
            float[] fingerAngles = { 6f, 80f, 95f, 60f };   // by depth: knuckle root, first, second, end joint
            float[] thumbAngles = { 22f, 38f, 45f, 30f };

            // bones in parent-first order
            var orderB = Enumerable.Range(0, n).OrderBy(i => { int c = 0; for (int p = parent[i]; p >= 0; p = parent[p]) c++; return c; }).ToArray();
            var m = new Matrix4x4[n];
            foreach (int i in orderB)
            {
                Matrix4x4 up = parent[i] >= 0 ? m[parent[i]] : Matrix4x4.identity;
                int fi = finger[i];
                float clench = fi < 0 ? 0f : pointing ? (fi == 1 ? 0f : 1f) : 1f;
                if (clench <= 0f || dirOf[fi] == Vector3.zero) { m[i] = up; continue; }
                Vector3 axis = Vector3.Cross(dirOf[fi], palm);   // turning about this moves the finger toward the palm
                if (axis.sqrMagnitude < 1e-6f) { m[i] = up; continue; }
                float[] table = fi == 0 ? thumbAngles : fingerAngles;
                float angle = table[Mathf.Min(depth[i], table.Length - 1)] * clench * (fi == 0 && pointing ? 0.9f : 1f);
                Vector3 pivot = bonePos[i];
                m[i] = up * Matrix4x4.Translate(pivot) * Matrix4x4.Rotate(Quaternion.AngleAxis(angle, axis.normalized)) * Matrix4x4.Translate(-pivot);
            }

            var outPos = new Vector3[pos.Length];
            for (int v = 0; v < pos.Length; v++)
            {
                BoneWeight w = weights[v];
                Vector3 p = pos[v];
                Vector3 r = Vector3.zero;
                float total = 0f;
                Add(ref r, ref total, m, w.boneIndex0, w.weight0, p, n);
                Add(ref r, ref total, m, w.boneIndex1, w.weight1, p, n);
                Add(ref r, ref total, m, w.boneIndex2, w.weight2, p, n);
                Add(ref r, ref total, m, w.boneIndex3, w.weight3, p, n);
                outPos[v] = total > 1e-5f ? r / total : p;
            }
            return outPos;
        }

        private static void Add(ref Vector3 r, ref float total, Matrix4x4[] m, int bone, float weight, Vector3 p, int n)
        {
            if (weight <= 0f || bone < 0 || bone >= n) return;
            r += m[bone].MultiplyPoint3x4(p) * weight;
            total += weight;
        }

        private static int Dominant(BoneWeight w)
        {
            int best = w.boneIndex0;
            float bw = w.weight0;
            if (w.weight1 > bw) { best = w.boneIndex1; bw = w.weight1; }
            if (w.weight2 > bw) { best = w.boneIndex2; bw = w.weight2; }
            if (w.weight3 > bw) { best = w.boneIndex3; }
            return best;
        }

        /// <summary>Each vertex goes to the bone whose segment (bone to child bone) it's closest to.</summary>
        private static int[] NearestBones(Vector3[] pos, Transform[] bones, Vector3[] bonePos)
        {
            var segA = new List<Vector3>();
            var segB = new List<Vector3>();
            var segBone = new List<int>();
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i] == null) continue;
                bool any = false;
                for (int j = 0; j < bones.Length; j++)
                    if (bones[j] != null && bones[j].parent == bones[i]) { segA.Add(bonePos[i]); segB.Add(bonePos[j]); segBone.Add(i); any = true; }
                if (!any)
                {
                    // a fingertip: extend it a little past the bone, the way its parent points
                    Vector3 dir = bones[i].parent != null ? bonePos[i] - bones[i].parent.position : Vector3.zero;
                    segA.Add(bonePos[i]); segB.Add(bonePos[i] + dir * 0.6f); segBone.Add(i);
                }
            }
            var owner = new int[pos.Length];
            for (int v = 0; v < pos.Length; v++)
            {
                float best = float.MaxValue;
                int who = -1;
                for (int s = 0; s < segA.Count; s++)
                {
                    float d = SegmentDistance(pos[v], segA[s], segB[s]);
                    if (d < best) { best = d; who = segBone[s]; }
                }
                owner[v] = who;
            }
            return owner;
        }

        private static float SegmentDistance(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return (p - (a + ab * t)).sqrMagnitude;
        }

        /// <summary>Where the thumb is: a bone named "thumb", else the hand's child bone pointing furthest from the fingers.</summary>
        private static Vector3 ThumbPoint(Transform[] bones, Vector3[] bonePos, HashSet<int> handSet, int hand, Vector3 wrist, Vector3 f)
        {
            int named = handSet.Where(i => bones[i].name.IndexOf("thumb", StringComparison.OrdinalIgnoreCase) >= 0)
                               .OrderByDescending(i => (bonePos[i] - wrist).sqrMagnitude).DefaultIfEmpty(-1).First();
            if (named >= 0) return bonePos[named];
            int odd = handSet.Where(i => i != hand && bones[i].parent == bones[hand])
                             .OrderBy(i => Vector3.Dot((bonePos[i] - wrist).normalized, f)).DefaultIfEmpty(-1).First();
            if (odd >= 0)
            {
                // the end of that chain
                int end = handSet.Where(i => bones[i].IsChildOf(bones[odd])).OrderByDescending(i => (bonePos[i] - wrist).sqrMagnitude).First();
                return bonePos[end];
            }
            return wrist + Vector3.Cross(f, Vector3.up);
        }

        /// <summary>A new mesh from the triangles <paramref name="keep"/> accepts, moved to the wrist, turned and scaled.</summary>
        private static Mesh Build(string name, Mesh src, Vector3[] pos, Vector3[] nrm, Vector2[] uv, Vector3 wrist, Quaternion rot, float scale, Func<int[], bool> keep) =>
            Build(name, src, pos, nrm, uv, wrist, rot, scale, keep, out _);

        private static Mesh Build(string name, Mesh src, Vector3[] pos, Vector3[] nrm, Vector2[] uv, Vector3 wrist, Quaternion rot, float scale, Func<int[], bool> keep, out List<int> order)
        {
            order = new List<int>();
            var map = new Dictionary<int, int>();
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var u = new List<Vector2>();
            var subs = new List<List<int>>();
            int total = 0;
            for (int s = 0; s < src.subMeshCount; s++)
            {
                int[] tris = src.GetTriangles(s);
                var outTris = new List<int>();
                var tri = new int[3];
                for (int i = 0; i + 2 < tris.Length; i += 3)
                {
                    tri[0] = tris[i]; tri[1] = tris[i + 1]; tri[2] = tris[i + 2];
                    if (!keep(tri)) continue;
                    foreach (int idx in tri)
                    {
                        if (!map.TryGetValue(idx, out int to))
                        {
                            to = v.Count;
                            map[idx] = to;
                            order.Add(idx);
                            v.Add(rot * (pos[idx] - wrist) * scale);
                            n.Add(rot * nrm[idx]);
                            u.Add(uv[idx]);
                        }
                        outTris.Add(to);
                    }
                }
                subs.Add(outTris);
                total += outTris.Count;
            }
            if (total == 0) return null;
            var m = new Mesh { name = name };
            if (v.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(v);
            m.SetNormals(n);
            m.SetUVs(0, u);
            m.subMeshCount = subs.Count;
            for (int s = 0; s < subs.Count; s++) m.SetTriangles(subs[s], s);
            if (n.All(x => x == Vector3.zero)) m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }
    }
}
