using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Path = System.IO.Path;
using System.Linq;
using BepInEx;
using RoR2;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Rendering;

namespace SurvivorForge
{
    [BepInPlugin("com.ronecfrost.survivorforge", "Survivor Forge", "0.1.0")]
    public sealed class ForgePlugin : BaseUnityPlugin
    {
        const int Layer = 31;
        static readonly string[] BodyNames = { "Commando", "Huntress", "Bandit2", "Loader", "Captain", "Merc", "Engi", "Mage", "Toolbot", "Treebot", "Croco", "Railgunner", "VoidSurvivor", "Seeker", "Chef", "FalseSon" };
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        GameObject stage, model, donor, cameraObject;
        Camera preview;
        RenderTexture target;
        Renderer[] donorRenderers = Array.Empty<Renderer>();
        readonly List<Part> parts = new List<Part>();
        readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
        Transform[] bones = Array.Empty<Transform>();
        string baseName = "Commando", donorName = "Loader", status = "Choose a base and donor.";
        int baseIndex, donorIndex = 3, donorPart, submesh = -1, selected, boneIndex;
        bool open;
        float yaw = 180f, pitch = 8f, zoom = 1f;
        Vector2 leftScroll, rightScroll, donorScroll, boneScroll;
        Rect window;
        CursorLockMode previousLock;
        bool previousVisible;

        sealed class Part
        {
            public Renderer renderer;
            public string source, sourcePath, bone;
            public int submesh = -1;
            public bool added;
            public Mesh originalMesh;
        }
        [Serializable] sealed class Recipe
        {
            public string baseSurvivor;
            public List<RecipePart> parts = new List<RecipePart>();
        }
        [Serializable] sealed class RecipePart
        {
            public string source, sourcePath, bone, name;
            public int submesh;
            public bool added, visible;
            public Vector3 position, rotation, scale;
            public Color[] colors;
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.F8))
            {
                if (open) Close();
                else if (Run.instance) status = "Open Survivor Forge outside an active run.";
                else Open();
            }
            if (open && Run.instance) Close();
        }
        void Open()
        {
            open = true;
            previousLock = Cursor.lockState;
            previousVisible = Cursor.visible;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            window = new Rect(12, 12, Mathf.Max(500, Screen.width - 24), Mathf.Max(350, Screen.height - 24));
            Guard(() => { EnsureStage(); if (!model) LoadBase(BodyNames[baseIndex]); if (!donor) LoadDonor(BodyNames[donorIndex]); });
        }
        void Close()
        {
            open = false;
            Cursor.lockState = previousLock;
            Cursor.visible = previousVisible;
            if (stage) stage.SetActive(false);
            if (donor) donor.SetActive(false);
        }
        void OnDestroy()
        {
            if (open) Close();
            if (stage) Destroy(stage);
            if (target) { target.Release(); Destroy(target); }
            foreach (var item in owned) if (item) Destroy(item);
        }
        void Guard(Action action)
        {
            try { action(); }
            catch (Exception e) { status = e.Message; Logger.LogWarning(e); }
        }
        void EnsureStage()
        {
            if (stage) { stage.SetActive(true); return; }
            stage = new GameObject("SurvivorForge_Preview");
            DontDestroyOnLoad(stage);
            stage.transform.position = new Vector3(0, -10000, 0);
            stage.layer = Layer;
            target = new RenderTexture(768, 768, 24, RenderTextureFormat.ARGB32);
            target.Create();
            cameraObject = new GameObject("ForgeCamera");
            cameraObject.transform.SetParent(stage.transform, false);
            preview = cameraObject.AddComponent<Camera>();
            preview.enabled = false;
            preview.targetTexture = target;
            preview.clearFlags = CameraClearFlags.SolidColor;
            preview.backgroundColor = new Color(.13f, .15f, .18f);
            preview.cullingMask = 1 << Layer;
            preview.nearClipPlane = .03f;
            preview.farClipPlane = 100f;
            preview.orthographic = true;
            foreach (var angle in new[] { new Vector3(35, 45, 0), new Vector3(25, 225, 0) })
            {
                var go = new GameObject("ForgeLight");
                go.transform.SetParent(stage.transform, false);
                go.transform.rotation = Quaternion.Euler(angle);
                var light = go.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = .85f;
                light.cullingMask = 1 << Layer;
            }
        }
        GameObject SourceModel(string name)
        {
            // Known addressable paths first; catalog fallback for DLC and other installed survivors.
            string prefix = name == "Railgunner" || name == "VoidSurvivor" ? "DLC1" :
                name == "Seeker" || name == "Chef" || name == "FalseSon" ? "DLC2" : "Base";
            GameObject body = null;
            try { body = Addressables.LoadAssetAsync<GameObject>("RoR2/" + prefix + "/" + name + "/" + name + "Body.prefab").WaitForCompletion(); }
            catch { }
            if (!body)
            {
                foreach (var candidate in Resources.FindObjectsOfTypeAll<CharacterBody>())
                    if (candidate && candidate.gameObject.name == name + "Body") { body = candidate.gameObject; break; }
            }
            if (!body) throw new InvalidOperationException("Body not found: " + name);
            var locator = body.GetComponent<ModelLocator>();
            if (!locator || !locator.modelTransform) throw new InvalidOperationException("Model locator unavailable: " + name);
            return locator.modelTransform.gameObject;
        }
        GameObject CloneModel(string name, bool active)
        {
            var container = new GameObject("Forge_" + name);
            container.transform.SetParent(stage.transform, false);
            container.SetActive(false);
            var clone = Instantiate(SourceModel(name), container.transform, false);
            clone.transform.localPosition = Vector3.zero;
            // Preview only: no gameplay controllers, colliders, particles or audio.
            foreach (var b in clone.GetComponentsInChildren<MonoBehaviour>(true)) if (b) DestroyImmediate(b);
            foreach (var b in clone.GetComponentsInChildren<Collider>(true)) b.enabled = false;
            foreach (var b in clone.GetComponentsInChildren<AudioSource>(true)) b.enabled = false;
            foreach (var b in clone.GetComponentsInChildren<Animator>(true)) b.enabled = false;
            foreach (var b in clone.GetComponentsInChildren<Light>(true)) b.enabled = false;
            foreach (var b in clone.GetComponentsInChildren<ParticleSystemRenderer>(true)) b.enabled = false;
            foreach (var t in clone.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Layer;
            container.SetActive(active);
            return container;
        }
        static Mesh MeshOf(Renderer r)
        {
            if (r is SkinnedMeshRenderer sk) return sk.sharedMesh;
            var mf = r.GetComponent<MeshFilter>();
            return mf ? mf.sharedMesh : null;
        }
        static Renderer[] MeshRenderers(GameObject root) => root.GetComponentsInChildren<Renderer>(true).Where(r => MeshOf(r)).ToArray();
        static string PathOf(Transform root, Transform t)
        {
            var names = new List<string>();
            for (; t && t != root; t = t.parent) names.Add(t.name);
            names.Reverse(); return string.Join("/", names);
        }
        void LoadBase(string name)
        {
            var fresh = CloneModel(name, true);
            if (model) { model.SetActive(false); Destroy(model); }
            model = fresh; baseName = name; parts.Clear();
            foreach (var r in MeshRenderers(model))
                parts.Add(new Part { renderer = r, source = name, sourcePath = PathOf(model.transform, r.transform), originalMesh = MeshOf(r) });
            bones = model.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .SelectMany(r => r.bones).Where(t => t).Distinct().ToArray();
            if (bones.Length == 0) bones = model.GetComponentsInChildren<Transform>(true);
            selected = boneIndex = 0;
            status = name + ": " + parts.Count + " renderers, " + bones.Length + " bones.";
        }
        void LoadDonor(string name)
        {
            var fresh = CloneModel(name, false);
            if (donor) Destroy(donor);
            donor = fresh; donorName = name; donorRenderers = MeshRenderers(donor);
            donorPart = 0; submesh = -1;
            status = name + ": " + donorRenderers.Length + " donor renderers.";
        }
        Mesh Snapshot(Renderer r)
        {
            if (r is SkinnedMeshRenderer sk)
            {
                var mesh = new Mesh();
                sk.BakeMesh(mesh);
                return mesh;
            }
            var source = MeshOf(r);
            if (!source || !source.isReadable) throw new InvalidOperationException("Static mesh is not CPU-readable: " + r.name);
            return Instantiate(source);
        }
        void AddPart()
        {
            if (!model || donorRenderers.Length == 0 || bones.Length == 0) return;
            var source = donorRenderers[Mathf.Clamp(donorPart, 0, donorRenderers.Length - 1)];
            var bone = bones[Mathf.Clamp(boneIndex, 0, bones.Length - 1)];
            var mesh = Snapshot(source);
            try
            {
                if (mesh.vertexCount == 0) throw new InvalidOperationException("Empty donor mesh.");
                var mats = source.sharedMaterials;
                if (submesh >= 0)
                {
                    if (submesh >= mesh.subMeshCount || submesh >= mats.Length) throw new InvalidOperationException("Invalid submesh.");
                    var indices = mesh.GetTriangles(submesh);
                    if (indices.Length == 0) throw new InvalidOperationException("Empty submesh.");
                    // Compact to only the selected material island's referenced vertices.
                    var remap = new Dictionary<int, int>();
                    var vertices = mesh.vertices; var normals = mesh.normals; var uv = mesh.uv;
                    var vv = new List<Vector3>(); var nn = new List<Vector3>(); var uu = new List<Vector2>();
                    for (int i = 0; i < indices.Length; i++)
                    {
                        int old = indices[i], mapped;
                        if (!remap.TryGetValue(old, out mapped))
                        {
                            mapped = vv.Count; remap.Add(old, mapped); vv.Add(vertices[old]);
                            if (normals.Length == vertices.Length) nn.Add(normals[old]);
                            if (uv.Length == vertices.Length) uu.Add(uv[old]);
                        }
                        indices[i] = mapped;
                    }
                    mesh.Clear();
                    mesh.indexFormat = vv.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
                    mesh.SetVertices(vv); if (nn.Count == vv.Count) mesh.SetNormals(nn);
                    if (uu.Count == vv.Count) mesh.SetUVs(0, uu);
                    mesh.subMeshCount = 1; mesh.SetTriangles(indices, 0);
                    if (nn.Count != vv.Count) mesh.RecalculateNormals();
                    mats = new[] { mats[submesh] };
                }
                // Convert donor-local geometry to the donor root's coordinate frame.
                var matrix = donor.transform.worldToLocalMatrix * source.transform.localToWorldMatrix;
                var v = mesh.vertices;
                for (int i = 0; i < v.Length; i++) v[i] = matrix.MultiplyPoint3x4(v[i]);
                var n = mesh.normals;
                if (n.Length == v.Length)
                {
                    var normalMatrix = matrix.inverse.transpose;
                    for (int i = 0; i < n.Length; i++) n[i] = normalMatrix.MultiplyVector(n[i]).normalized;
                    mesh.normals = n;
                }
                mesh.vertices = v; mesh.RecalculateBounds();
                var center = mesh.bounds.center;
                for (int i = 0; i < v.Length; i++) v[i] -= center;
                mesh.vertices = v; mesh.RecalculateBounds();
                var go = new GameObject("Part_" + donorName + "_" + source.name);
                go.layer = Layer; go.transform.SetParent(bone, false);
                // Cancel the bone's bind-pose orientation and scale, with the part centered on the bone.
                go.transform.rotation = model.transform.rotation;
                var bs = bone.lossyScale;
                go.transform.localScale = new Vector3(1f / Mathf.Max(.0001f, Mathf.Abs(bs.x)), 1f / Mathf.Max(.0001f, Mathf.Abs(bs.y)), 1f / Mathf.Max(.0001f, Mathf.Abs(bs.z)));
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>(); renderer.sharedMaterials = mats;
                owned.Add(mesh);
                parts.Add(new Part { renderer = renderer, source = donorName, sourcePath = PathOf(donor.transform, source.transform), bone = PathOf(model.transform, bone), submesh = submesh, added = true, originalMesh = mesh });
                selected = parts.Count - 1; status = "Attached " + source.name + " to " + bone.name;
            }
            catch { Destroy(mesh); throw; }
        }
        void Tint(Part p, Color color)
        {
            var materials = p.renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                if (!materials[i]) continue;
                var m = new Material(materials[i]);
                if (m.HasProperty("_Color")) m.SetColor("_Color", color);
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
                materials[i] = m; owned.Add(m);
            }
            p.renderer.sharedMaterials = materials;
        }
        static Color ColorOf(Material m)
        {
            if (!m) return Color.white;
            if (m.HasProperty("_BaseColor")) return m.GetColor("_BaseColor");
            if (m.HasProperty("_Color")) return m.GetColor("_Color");
            return Color.white;
        }
        void OnGUI()
        {
            if (!open) return;
            window = GUI.Window(93216, window, DrawWindow, "Survivor Forge 0.1.0 — local development preview");
        }
        void DrawWindow(int id)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("F8: close | " + status);
            if (GUILayout.Button("Close", GUILayout.Width(70))) Close();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            float side = Mathf.Clamp(window.width * .25f, 190, 330);
            GUILayout.BeginVertical(GUILayout.Width(side));
            GUILayout.Label("Base survivor");
            baseIndex = Choice(BodyNames, baseIndex);
            if (GUILayout.Button("Load / reset base")) Guard(() => LoadBase(BodyNames[baseIndex]));
            GUILayout.Label("Model components");
            leftScroll = GUILayout.BeginScrollView(leftScroll, GUILayout.Height(Mathf.Max(70, window.height * .23f)));
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i]; if (!p.renderer) continue;
                GUILayout.BeginHorizontal();
                p.renderer.enabled = GUILayout.Toggle(p.renderer.enabled, "", GUILayout.Width(22));
                if (GUILayout.Toggle(selected == i, p.renderer.name, "Button")) selected = i;
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            GUILayout.Label("Donor survivor");
            donorIndex = Choice(BodyNames, donorIndex);
            if (GUILayout.Button("Load donor")) Guard(() => LoadDonor(BodyNames[donorIndex]));
            donorScroll = GUILayout.BeginScrollView(donorScroll, GUILayout.Height(Mathf.Max(70, window.height * .18f)));
            for (int i = 0; i < donorRenderers.Length; i++)
                if (GUILayout.Toggle(donorPart == i, donorRenderers[i].name, "Button") && donorPart != i) { donorPart = i; submesh = -1; }
            GUILayout.EndScrollView();
            if (donorRenderers.Length > 0)
            {
                int count = MeshOf(donorRenderers[donorPart]).subMeshCount;
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("<")) submesh = Mathf.Max(-1, submesh - 1);
                GUILayout.Label(submesh < 0 ? "Whole renderer" : "Material submesh " + submesh);
                if (GUILayout.Button(">")) submesh = Mathf.Min(count - 1, submesh + 1);
                GUILayout.EndHorizontal();
            }
            GUILayout.EndVertical();

            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            float size = Mathf.Max(100, Mathf.Min(window.width - side * 2 - 45, window.height - 165));
            Rect image = GUILayoutUtility.GetRect(size, size, GUILayout.ExpandWidth(false));
            if (target)
            {
                if (Event.current.type == EventType.Repaint) Guard(RenderPreview);
                GUI.DrawTexture(image, target, ScaleMode.ScaleToFit);
            }
            GUILayout.Label("Orbit"); yaw = GUILayout.HorizontalSlider(yaw, 0, 360);
            GUILayout.Label("Elevation"); pitch = GUILayout.HorizontalSlider(pitch, -35, 35);
            GUILayout.Label("Zoom"); zoom = GUILayout.HorizontalSlider(zoom, .45f, 2.5f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Front")) { yaw = 180; pitch = 0; }
            if (GUILayout.Button("Back")) { yaw = 0; pitch = 0; }
            if (GUILayout.Button("Side")) { yaw = 90; pitch = 0; }
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            GUILayout.BeginVertical(GUILayout.Width(side));
            rightScroll = GUILayout.BeginScrollView(rightScroll);
            GUILayout.Label("Attach donor to bone");
            boneScroll = GUILayout.BeginScrollView(boneScroll, GUILayout.Height(115));
            for (int i = 0; i < bones.Length; i++)
                if (GUILayout.Toggle(boneIndex == i, bones[i].name, "Button")) boneIndex = i;
            GUILayout.EndScrollView();
            if (GUILayout.Button("Attach selected donor")) Guard(AddPart);
            if (selected >= 0 && selected < parts.Count && parts[selected].renderer)
            {
                var p = parts[selected]; var t = p.renderer.transform;
                GUILayout.Label("Selected: " + p.renderer.name);
                GUILayout.Label(p.added ? "Rigid attachment" : "Original base renderer (rig retained)");
                if (p.added)
                {
                    t.localPosition = VectorControls("Position", t.localPosition, .025f);
                    var angles = t.localEulerAngles;
                    var nextAngles = VectorControls("Rotation", angles, 5f);
                    if (nextAngles != angles) t.localEulerAngles = nextAngles;
                    t.localScale = VectorControls("Scale", t.localScale, .05f, true);
                    if (GUILayout.Button("Remove attachment"))
                    {
                        Destroy(p.renderer.gameObject); parts.RemoveAt(selected); selected = Mathf.Max(0, selected - 1);
                        GUILayout.EndScrollView(); GUILayout.EndVertical(); GUILayout.EndHorizontal(); return;
                    }
                }
                GUILayout.Label("Material tint (all slots)");
                var mats = p.renderer.sharedMaterials;
                var color = mats.Length > 0 ? ColorOf(mats[0]) : Color.white;
                var next = new Color(Channel("R", color.r), Channel("G", color.g), Channel("B", color.b), color.a);
                if (Mathf.Abs(next.r - color.r) + Mathf.Abs(next.g - color.g) + Mathf.Abs(next.b - color.b) > .001f) Guard(() => Tint(p, next));
            }
            GUILayout.Space(8);
            if (GUILayout.Button("Export OBJ + MTL + recipe")) Guard(Export);
            GUILayout.Label("Local files only. OBJ is a posed snapshot, not an animated rig.");
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
        }
        static int Choice(string[] names, int index)
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("<", GUILayout.Width(28))) index = (index + names.Length - 1) % names.Length;
            GUILayout.Label(names[index]);
            if (GUILayout.Button(">", GUILayout.Width(28))) index = (index + 1) % names.Length;
            GUILayout.EndHorizontal(); return index;
        }
        static float Channel(string label, float value)
        {
            GUILayout.BeginHorizontal(); GUILayout.Label(label, GUILayout.Width(18));
            float next = GUILayout.HorizontalSlider(value, 0, 1); GUILayout.EndHorizontal(); return next;
        }
        static Vector3 VectorControls(string label, Vector3 v, float step, bool positive = false)
        {
            GUILayout.Label(label);
            for (int i = 0; i < 3; i++)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("XYZ"[i].ToString(), GUILayout.Width(15));
                if (GUILayout.Button("-", GUILayout.Width(25))) v[i] -= step;
                GUILayout.Label(v[i].ToString("0.000", Inv));
                if (GUILayout.Button("+", GUILayout.Width(25))) v[i] += step;
                if (positive) v[i] = Mathf.Max(.001f, v[i]);
                GUILayout.EndHorizontal();
            }
            return v;
        }
        void RenderPreview()
        {
            if (!model || !preview || !stage.activeInHierarchy) return;
            var renderers = parts.Where(p => p.renderer && p.renderer.enabled && p.renderer.gameObject.activeInHierarchy).Select(p => p.renderer).ToArray();
            if (renderers.Length == 0) return;
            Bounds bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            var rot = Quaternion.Euler(pitch, yaw, 0);
            preview.transform.position = bounds.center + rot * new Vector3(0, 0, -Mathf.Max(4, bounds.size.magnitude * 2));
            preview.transform.rotation = rot;
            preview.orthographicSize = Mathf.Max(.05f, bounds.size.magnitude * .58f / zoom);
            preview.Render();
        }
        static string F(float n) => n.ToString("R", Inv);
        static string Safe(string n) => string.Concat(n.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_'));
        void Export()
        {
            if (!model) throw new InvalidOperationException("No model loaded.");
            string directory = Path.Combine(Paths.BepInExRootPath, "SurvivorForge", DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", Inv));
            Directory.CreateDirectory(directory);
            var recipe = new Recipe { baseSurvivor = baseName };
            int offset = 1, uvOffset = 1, normalOffset = 1, count = 0;
            using (var obj = new StreamWriter(Path.Combine(directory, "character.obj")))
            using (var mtl = new StreamWriter(Path.Combine(directory, "character.mtl")))
            {
                obj.WriteLine("# Survivor Forge local posed mesh export");
                obj.WriteLine("mtllib character.mtl");
                foreach (var part in parts)
                {
                    var r = part.renderer; if (!r) continue;
                    var tr = r.transform;
                    recipe.parts.Add(new RecipePart { source = part.source, sourcePath = part.sourcePath, bone = part.bone, name = r.name, submesh = part.submesh, added = part.added, visible = r.enabled, position = tr.localPosition, rotation = tr.localEulerAngles, scale = tr.localScale, colors = r.sharedMaterials.Select(ColorOf).ToArray() });
                    if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                    Mesh mesh = null;
                    try
                    {
                        mesh = Snapshot(r);
                        var vertices = mesh.vertices; var uv = mesh.uv; var normals = mesh.normals;
                        var matrix = model.transform.worldToLocalMatrix * tr.localToWorldMatrix;
                        var nm = matrix.inverse.transpose;
                        obj.WriteLine("o " + Safe(r.name) + "_" + count);
                        foreach (var v0 in vertices) { var v = matrix.MultiplyPoint3x4(v0); obj.WriteLine("v " + F(-v.x) + " " + F(v.y) + " " + F(v.z)); }
                        bool hasUV = uv.Length == vertices.Length, hasNormal = normals.Length == vertices.Length;
                        if (hasUV) foreach (var u in uv) obj.WriteLine("vt " + F(u.x) + " " + F(u.y));
                        if (hasNormal) foreach (var n0 in normals) { var n = nm.MultiplyVector(n0).normalized; obj.WriteLine("vn " + F(-n.x) + " " + F(n.y) + " " + F(n.z)); }
                        var materials = r.sharedMaterials;
                        for (int s = 0; s < mesh.subMeshCount; s++)
                        {
                            if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                            string key = "part_" + count + "_mat_" + s;
                            var material = s < materials.Length ? materials[s] : null;
                            var color = ColorOf(material);
                            mtl.WriteLine("newmtl " + key);
                            mtl.WriteLine("Kd " + F(color.r) + " " + F(color.g) + " " + F(color.b));
                            mtl.WriteLine("d " + F(color.a));
                            if (material)
                            {
                                var texture = material.HasProperty("_MainTex") ? material.GetTexture("_MainTex") :
                                    material.HasProperty("_BaseMap") ? material.GetTexture("_BaseMap") : null;
                                if (texture && SaveTexture(texture, Path.Combine(directory, key + ".png"))) mtl.WriteLine("map_Kd " + key + ".png");
                            }
                            obj.WriteLine("usemtl " + key);
                            var tri = mesh.GetTriangles(s);
                            string Index(int i) => (offset + i).ToString(Inv) + (hasUV || hasNormal ? "/" + (hasUV ? (uvOffset + i).ToString(Inv) : "") : "") + (hasNormal ? "/" + (normalOffset + i).ToString(Inv) : "");
                            // Reflection on X converts Unity handedness; reverse triangle winding.
                            for (int i = 0; i + 2 < tri.Length; i += 3)
                                obj.WriteLine("f " + Index(tri[i]) + " " + Index(tri[i + 2]) + " " + Index(tri[i + 1]));
                        }
                        offset += vertices.Length;
                        if (hasUV) uvOffset += uv.Length;
                        if (hasNormal) normalOffset += normals.Length;
                        count++;
                    }
                    catch (Exception e)
                    {
                        // Abort instead of continuing with invalid OBJ indices.
                        throw new InvalidOperationException("Export failed at " + r.name + ": " + e.Message, e);
                    }
                    finally { if (mesh) Destroy(mesh); }
                }
            }
            File.WriteAllText(Path.Combine(directory, "recipe.json"), JsonUtility.ToJson(recipe, true));
            status = "Exported " + count + " parts to BepInEx/SurvivorForge/" + Path.GetFileName(directory);
            Logger.LogInfo(status);
        }
        bool SaveTexture(Texture source, string path)
        {
            RenderTexture rt = null; Texture2D copy = null;
            var old = RenderTexture.active;
            try
            {
                int w = Mathf.Clamp(source.width, 1, 2048), h = Mathf.Clamp(source.height, 1, 2048);
                rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;
                copy = new Texture2D(w, h, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0, 0, w, h), 0, 0); copy.Apply();
                File.WriteAllBytes(path, copy.EncodeToPNG()); return true;
            }
            catch (Exception e) { Logger.LogWarning("Texture export skipped: " + e.Message); return false; }
            finally { RenderTexture.active = old; if (rt) RenderTexture.ReleaseTemporary(rt); if (copy) Destroy(copy); }
        }
    }
}
