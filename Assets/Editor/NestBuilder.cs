// Menu: Tools > Penguin Nest > Build Nest Around Egg
//   - Builds a mound of small rocks (an Adelie penguin nest) under the "Egg" object.
//   - Puts the egg on top of the rocks and gives it an egg shape.
// Menu: Tools > Penguin Nest > Remove Nest
//   - Deletes the rocks and puts the egg back as it was (sphere, original position).
//
// The rocks are only visual: they have no colliders. The egg keeps its colliders,
// its scripts and its trigger, so the gameplay does not change.

using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class NestBuilder
{
    const string Folder = "Assets/Nest";
    const string RootName = "Nest";
    const string PrefKey = "PenguinNest_Original_";

    // Nest shape, in "egg units" (1 = default egg of radius 0.5).
    const float MoundRadius = 1.05f;   // radius of the rock pile
    const float MoundHeight = 0.32f;   // height of the pile in the centre
    const float EggSink = 0.08f;       // how much the egg sinks into the pile
    const float EggLength = 0.95f;     // egg length (long axis)
    const float EggWidth = 0.70f;      // egg width

    [MenuItem("Tools/Penguin Nest/Build Nest Around Egg")]
    public static void Build()
    {
        if (EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("Penguin Nest",
                "Stop Play mode first (press the Play button again), then run this menu.", "OK");
            return;
        }

        GameObject egg = FindEgg();
        if (egg == null)
        {
            EditorUtility.DisplayDialog("Penguin Nest",
                "No object called \"Egg\" was found in the open scene. Open SampleScene first.", "OK");
            return;
        }

        // If a nest already exists, put the egg back first so we always start from the original state.
        if (GameObject.Find(RootName) != null) Remove();

        SaveOriginal(egg);
        EnsureFolder();

        Material[] rockMaterials = CreateRockMaterials();
        Mesh[] rockMeshes = CreateRockMeshes(6);
        Mesh eggMesh = CreateEggMesh();

        float unit = Mathf.Max(egg.transform.lossyScale.x, egg.transform.lossyScale.z);
        Vector3 center = egg.transform.position;
        float groundY = FindGroundY(egg, center, 0.5f * unit);

        // 1. Rock mound
        GameObject root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Build Penguin Nest");
        root.transform.position = new Vector3(center.x, groundY, center.z);

        Random.State oldState = Random.state;
        Random.InitState(12345);

        int index = 0;
        // Bottom layer: fills the whole circle so there are no holes.
        index = FillLayer(root.transform, 70, MoundRadius, 0.45f, 0.13f, 0.22f, unit, rockMeshes, rockMaterials, index);
        // Top layer: smaller rocks that form the surface of the mound.
        index = FillLayer(root.transform, 55, MoundRadius * 0.85f, 1.0f, 0.10f, 0.17f, unit, rockMeshes, rockMaterials, index);

        Random.state = oldState;

        // 2. Egg shape (only the visible mesh changes; colliders stay the same).
        MeshFilter filter = egg.GetComponent<MeshFilter>();
        if (filter != null)
        {
            Undo.RecordObject(filter, "Egg shape");
            filter.sharedMesh = eggMesh;
        }

        // 3. Put the egg on top of the rocks.
        float eggHalfHeight = 0.5f * EggWidth * unit;
        float moundTop = SurfaceHeight(0f) * unit;
        float newEggY = groundY + moundTop - EggSink * unit + eggHalfHeight;
        float delta = newEggY - center.y;

        Undo.RecordObject(egg.transform, "Move egg onto nest");
        egg.transform.position = new Vector3(center.x, newEggY, center.z);

        // The incubating penguin is a child of the egg: keep it sitting on the nest, not floating.
        float childLift = moundTop - EggSink * unit;
        foreach (Transform child in egg.transform)
        {
            Undo.RecordObject(child, "Move incubating penguin");
            child.position -= Vector3.up * (delta - childLift);
        }

        EditorSceneManager.MarkSceneDirty(egg.scene);
        Selection.activeGameObject = root;
        Debug.Log("Penguin nest created with " + index + " rocks. The egg is on top. Save the scene (Cmd+S).");
    }

    [MenuItem("Tools/Penguin Nest/Remove Nest")]
    public static void Remove()
    {
        GameObject old = GameObject.Find(RootName);
        if (old != null) Undo.DestroyObjectImmediate(old);

        GameObject egg = FindEgg();
        if (egg == null || !EditorPrefs.HasKey(PrefKey + "egg")) return;

        Undo.RecordObject(egg.transform, "Restore egg");
        egg.transform.position = ParseVector(EditorPrefs.GetString(PrefKey + "egg"));

        int i = 0;
        foreach (Transform child in egg.transform)
        {
            string key = PrefKey + "child" + i;
            if (EditorPrefs.HasKey(key))
            {
                Undo.RecordObject(child, "Restore child");
                child.localPosition = ParseVector(EditorPrefs.GetString(key));
            }
            i++;
        }

        MeshFilter filter = egg.GetComponent<MeshFilter>();
        if (filter != null)
        {
            Undo.RecordObject(filter, "Restore egg mesh");
            filter.sharedMesh = BuiltinSphere();
        }

        EditorSceneManager.MarkSceneDirty(egg.scene);
    }

    // ---------- helpers ----------

    static float SurfaceHeight(float r)
    {
        // Dome shape, a bit lower in the very centre (a small cup for the egg).
        float x = Mathf.Clamp01(r / MoundRadius);
        float dome = MoundHeight * (1f - x * x);
        float cup = 0.06f * Mathf.Exp(-(r * r) / 0.06f);
        return Mathf.Max(0.02f, dome - cup);
    }

    static int FillLayer(Transform parent, int count, float radius, float heightFactor,
                         float minSize, float maxSize, float unit,
                         Mesh[] meshes, Material[] materials, int index)
    {
        float golden = Mathf.PI * (3f - Mathf.Sqrt(5f));
        for (int i = 0; i < count; i++)
        {
            float r = radius * Mathf.Sqrt((i + 0.5f) / count) + Random.Range(-0.04f, 0.04f);
            float a = i * golden + Random.Range(-0.2f, 0.2f);
            float size = Random.Range(minSize, maxSize);
            float y = SurfaceHeight(Mathf.Abs(r)) * heightFactor - size * 0.15f;
            Vector3 local = new Vector3(Mathf.Cos(a) * r, Mathf.Max(size * 0.2f, y), Mathf.Sin(a) * r) * unit;
            CreatePebble(parent, local, size * unit, meshes, materials, index++);
        }
        return index;
    }

    static void CreatePebble(Transform parent, Vector3 localPos, float size, Mesh[] meshes, Material[] materials, int index)
    {
        GameObject rock = new GameObject("Rock_" + index.ToString("000"));
        rock.transform.SetParent(parent, false);
        rock.transform.localPosition = localPos;
        rock.transform.localRotation = Quaternion.Euler(Random.Range(-20f, 20f), Random.Range(0f, 360f), Random.Range(-20f, 20f));
        rock.transform.localScale = new Vector3(size * Random.Range(0.9f, 1.3f),
                                                size * Random.Range(0.55f, 0.8f),
                                                size * Random.Range(0.8f, 1.2f));
        rock.AddComponent<MeshFilter>().sharedMesh = meshes[Random.Range(0, meshes.Length)];
        rock.AddComponent<MeshRenderer>().sharedMaterial = materials[Random.Range(0, materials.Length)];
    }

    static GameObject FindEgg()
    {
        GameObject egg = GameObject.Find("Egg");
        if (egg != null) return egg;
        try { return GameObject.FindWithTag("Egg"); }
        catch (UnityException) { return null; }
    }

    static float FindGroundY(GameObject egg, Vector3 center, float eggRadius)
    {
        Vector3 start = center + Vector3.up * 3f;
        RaycastHit[] hits = Physics.RaycastAll(start, Vector3.down, 30f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.NegativeInfinity;
        foreach (RaycastHit hit in hits)
        {
            Transform t = hit.collider.transform;
            if (t == egg.transform || t.IsChildOf(egg.transform)) continue;
            if (hit.point.y > best) best = hit.point.y;
        }
        if (float.IsNegativeInfinity(best) || best > center.y) return center.y - eggRadius;
        return best;
    }

    static void SaveOriginal(GameObject egg)
    {
        EditorPrefs.SetString(PrefKey + "egg", FormatVector(egg.transform.position));
        int i = 0;
        foreach (Transform child in egg.transform)
        {
            EditorPrefs.SetString(PrefKey + "child" + i, FormatVector(child.localPosition));
            i++;
        }
    }

    static string FormatVector(Vector3 v)
    {
        return v.x.ToString("R", CultureInfo.InvariantCulture) + ";" +
               v.y.ToString("R", CultureInfo.InvariantCulture) + ";" +
               v.z.ToString("R", CultureInfo.InvariantCulture);
    }

    static Vector3 ParseVector(string s)
    {
        string[] p = s.Split(';');
        return new Vector3(float.Parse(p[0], CultureInfo.InvariantCulture),
                           float.Parse(p[1], CultureInfo.InvariantCulture),
                           float.Parse(p[2], CultureInfo.InvariantCulture));
    }

    static Mesh BuiltinSphere()
    {
        GameObject temp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Mesh mesh = temp.GetComponent<MeshFilter>().sharedMesh;
        Object.DestroyImmediate(temp);
        return mesh;
    }

    static void EnsureFolder()
    {
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets", "Nest");
    }

    static Material[] CreateRockMaterials()
    {
        Color[] colors =
        {
            new Color(0.35f, 0.34f, 0.33f),
            new Color(0.45f, 0.43f, 0.40f),
            new Color(0.27f, 0.27f, 0.28f),
            new Color(0.52f, 0.50f, 0.47f)
        };

        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");

        var list = new List<Material>();
        for (int i = 0; i < colors.Length; i++)
        {
            string path = Folder + "/NestRock_" + i + ".mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.shader = shader;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", colors[i]);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", colors[i]);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.15f);
            if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.15f);
            EditorUtility.SetDirty(mat);
            list.Add(mat);
        }
        AssetDatabase.SaveAssets();
        return list.ToArray();
    }

    // ---------- meshes ----------

    // Egg lying on its side: long axis along X, one end a bit wider than the other.
    static Mesh CreateEggMesh()
    {
        string path = Folder + "/EggMesh.asset";
        Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        bool isNew = mesh == null;
        if (isNew) mesh = new Mesh();

        const int rings = 28;     // along the long axis
        const int segments = 36;  // around the egg
        var verts = new List<Vector3>();
        var tris = new List<int>();

        // Pole at the start.
        verts.Add(new Vector3(-EggLength * 0.5f, 0f, 0f));
        for (int i = 1; i < rings; i++)
        {
            float t = Mathf.PI * i / rings;
            float x = -Mathf.Cos(t) * EggLength * 0.5f;
            float radius = 0.5f * EggWidth * Mathf.Sin(t) * (1f + 0.12f * Mathf.Cos(t));
            for (int s = 0; s < segments; s++)
            {
                float a = 2f * Mathf.PI * s / segments;
                verts.Add(new Vector3(x, Mathf.Cos(a) * radius, Mathf.Sin(a) * radius));
            }
        }
        verts.Add(new Vector3(EggLength * 0.5f, 0f, 0f));
        int last = verts.Count - 1;

        // Cap at the start.
        for (int s = 0; s < segments; s++)
        {
            tris.Add(0); tris.Add(1 + (s + 1) % segments); tris.Add(1 + s);
        }
        // Body.
        for (int i = 0; i < rings - 2; i++)
        {
            int a0 = 1 + i * segments, b0 = 1 + (i + 1) * segments;
            for (int s = 0; s < segments; s++)
            {
                int s1 = (s + 1) % segments;
                tris.Add(a0 + s); tris.Add(a0 + s1); tris.Add(b0 + s);
                tris.Add(a0 + s1); tris.Add(b0 + s1); tris.Add(b0 + s);
            }
        }
        // Cap at the end.
        int lastRing = 1 + (rings - 2) * segments;
        for (int s = 0; s < segments; s++)
        {
            tris.Add(last); tris.Add(lastRing + s); tris.Add(lastRing + (s + 1) % segments);
        }

        // Slight tilt so it does not look perfectly placed.
        Quaternion tilt = Quaternion.Euler(0f, 25f, 6f);
        for (int i = 0; i < verts.Count; i++) verts[i] = tilt * verts[i];

        mesh.Clear();
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        FixWinding(mesh);
        mesh.RecalculateBounds();

        if (isNew) AssetDatabase.CreateAsset(mesh, path);
        else EditorUtility.SetDirty(mesh);
        AssetDatabase.SaveAssets();
        return mesh;
    }

    // Makes sure the triangles face outwards (normals pointing away from the centre).
    static void FixWinding(Mesh mesh)
    {
        Vector3[] v = mesh.vertices;
        Vector3[] n = mesh.normals;
        float dot = 0f;
        for (int i = 0; i < v.Length; i++) dot += Vector3.Dot(v[i], n[i]);
        if (dot >= 0f) return;

        int[] t = mesh.triangles;
        for (int i = 0; i < t.Length; i += 3)
        {
            int tmp = t[i + 1]; t[i + 1] = t[i + 2]; t[i + 2] = tmp;
        }
        mesh.triangles = t;
        mesh.RecalculateNormals();
    }

    // Low-poly rocks: a subdivided icosahedron with random bumps.
    static Mesh[] CreateRockMeshes(int count)
    {
        var meshes = new Mesh[count];
        for (int m = 0; m < count; m++)
        {
            string path = Folder + "/NestRockMesh_" + m + ".asset";
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool isNew = mesh == null;
            if (isNew) mesh = new Mesh();
            BuildRock(mesh, 1000 + m * 17);
            if (isNew) AssetDatabase.CreateAsset(mesh, path);
            else EditorUtility.SetDirty(mesh);
            meshes[m] = mesh;
        }
        AssetDatabase.SaveAssets();
        return meshes;
    }

    static void BuildRock(Mesh mesh, int seed)
    {
        float t = (1f + Mathf.Sqrt(5f)) / 2f;
        var verts = new List<Vector3>
        {
            new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
            new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
            new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1)
        };
        var tris = new List<int>
        {
            0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11,
            1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
            3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9,
            4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
        };

        var midCache = new Dictionary<long, int>();
        var newTris = new List<int>();
        for (int i = 0; i < tris.Count; i += 3)
        {
            int a = tris[i], b = tris[i + 1], c = tris[i + 2];
            int ab = Mid(a, b, verts, midCache), bc = Mid(b, c, verts, midCache), ca = Mid(c, a, verts, midCache);
            newTris.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
        }

        Random.State old = Random.state;
        Random.InitState(seed);
        for (int i = 0; i < verts.Count; i++)
            verts[i] = verts[i].normalized * (0.5f * Random.Range(0.82f, 1.12f));
        Random.state = old;

        var flatVerts = new Vector3[newTris.Count];
        var flatTris = new int[newTris.Count];
        for (int i = 0; i < newTris.Count; i++)
        {
            flatVerts[i] = verts[newTris[i]];
            flatTris[i] = i;
        }

        mesh.Clear();
        mesh.vertices = flatVerts;
        mesh.triangles = flatTris;
        mesh.RecalculateNormals();
        FixWinding(mesh);
        mesh.RecalculateBounds();
    }

    static int Mid(int a, int b, List<Vector3> verts, Dictionary<long, int> cache)
    {
        long key = a < b ? ((long)a << 32) + b : ((long)b << 32) + a;
        if (cache.TryGetValue(key, out int idx)) return idx;
        verts.Add((verts[a] + verts[b]) * 0.5f);
        idx = verts.Count - 1;
        cache[key] = idx;
        return idx;
    }
}
