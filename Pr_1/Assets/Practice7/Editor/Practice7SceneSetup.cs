using System.Collections.Generic;
using System.IO;
using Unity.Scenes;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;

// редакторский инструмент настраивает импорт модели создает материал с latios vertex skinning префаб и сцену 7 практики
[InitializeOnLoad]
public static class Practice7SceneSetup
{
    public const string ScenesDir = "Assets/Practice7/Scenes";
    public const string PrefabsDir = "Assets/Practice7/Prefabs";
    public const string MaterialsDir = "Assets/Practice7/Materials";
    public const string MainScenePath = "Assets/Practice7/Scenes/Practice7Scene.unity";
    public const string SubScenePath = "Assets/Practice7/Scenes/Practice7SubScene.unity";
    public const string UnitPrefabPath = "Assets/Practice7/Prefabs/Pr7AnimatedUnit.prefab";
    public const string ShaderPath = "Assets/Practice7/Shaders/Pr7SkinnedLit.shadergraph";
    public const string MaterialPath = "Assets/Practice7/Materials/Pr7CharacterMat.mat";

    const string PackRoot = "Assets/Practice7/Models/Hodaart/HodaartLowPolyCharacterCollection3";
    const string ModelPath = PackRoot + "/Models/Character 01/Character 01 T-Pose.fbx";
    const string TexturePath = PackRoot + "/Textures/Characters Color Pallet.png";
    const string RunClipPath = PackRoot + "/Animations/Running.anim";
    const string IdleClipPath = PackRoot + "/Animations/Idle.anim";
    const string AttackClipPath = PackRoot + "/Animations/Dance 1.anim";

    // при первой загрузке скриптов после установки latios проверяет define symbols и один раз собирает сцену 7 практики
    static Practice7SceneSetup()
    {
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || Application.isBatchMode) return;
            EnsureDefineSymbols();
            if (!File.Exists(MainScenePath) || !File.Exists(UnitPrefabPath))
            {
                Rebuild();
            }
        };
    }

    // добавляет недостающие scripting define symbols для latios framework и mecanim v2 если редактор перезаписал их из памяти
    public static void EnsureDefineSymbols()
    {
        var target = NamedBuildTarget.Standalone;
        string current = PlayerSettings.GetScriptingDefineSymbols(target);
        var set = new HashSet<string>(current.Split(';'));
        set.Remove("");

        bool changed = false;
        string[] required =
        {
            "UNITY_BURST_EXPERIMENTAL_ATOMIC_INTRINSICS",
            "LATIOS_TRANSFORMS_UNITY"
        };

        foreach (string symbol in required)
        {
            if (set.Add(symbol)) changed = true;
        }

        if (changed)
        {
            PlayerSettings.SetScriptingDefineSymbols(target, string.Join(";", set));
            Debug.Log("PRACTICE7_DEFINES_UPDATED");
        }
    }

    [MenuItem("Tools/Practice 7/Create or open scene")]
    public static void BuildOrOpen()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (File.Exists(MainScenePath) && File.Exists(SubScenePath) && File.Exists(UnitPrefabPath))
        {
            EditorSceneManager.OpenScene(MainScenePath);
            return;
        }
        Rebuild();
    }

    [MenuItem("Tools/Practice 7/Rebuild scene from scratch")]
    public static void Rebuild()
    {
        EnsureDefineSymbols();
        Directory.CreateDirectory(ScenesDir);
        Directory.CreateDirectory(PrefabsDir);
        Directory.CreateDirectory(MaterialsDir);
        AssetDatabase.Refresh();

        // проверяем и применяем настройки импорта модели из методички optimize game objects и anim compression off
        ConfigureModelImportSettings();

        // создаем материал на основе shader graph с нодой latios vertex skinning и палитрой персонажа
        Material charMaterial = CreateSkinnedMaterial();

        // собираем префаб анимированного агента с practice6unitauthoring и animationclipsauthoring
        GameObject unitPrefab = CreateAnimatedUnitPrefab(charMaterial);

        // копируем готовую сцену и subscene из 6 практики чтобы сохранить лабиринт и ui без дублирования кода
        if (File.Exists(SubScenePath)) AssetDatabase.DeleteAsset(SubScenePath);
        if (File.Exists(MainScenePath)) AssetDatabase.DeleteAsset(MainScenePath);

        if (!AssetDatabase.CopyAsset("Assets/Practice6/Scenes/Practice6SubScene.unity", SubScenePath))
            throw new System.InvalidOperationException("Cannot copy Practice6SubScene.unity");
        if (!AssetDatabase.CopyAsset("Assets/Practice6/Scenes/Practice6Scene.unity", MainScenePath))
            throw new System.InvalidOperationException("Cannot copy Practice6Scene.unity");

        // заменяем в копии subscene шарики 6 практики на наш новый 3d префаб с анимациями
        var subScene = EditorSceneManager.OpenScene(SubScenePath, OpenSceneMode.Single);
        var spawnPositions = new List<Vector3>();
        var oldUnits = new List<GameObject>();

        foreach (var root in subScene.GetRootGameObjects())
        {
            var grid = root.GetComponent<Practice6GridAuthoring>();
            if (grid != null)
            {
                grid.unitPrefab = unitPrefab;
                EditorUtility.SetDirty(grid);
            }

            if (root.GetComponent<Practice6UnitAuthoring>() != null)
            {
                spawnPositions.Add(new Vector3(root.transform.position.x, 0f, root.transform.position.z));
                oldUnits.Add(root);
            }
        }

        foreach (var oldUnit in oldUnits)
        {
            Object.DestroyImmediate(oldUnit);
        }

        for (int i = 0; i < spawnPositions.Count; i++)
        {
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(unitPrefab);
            instance.name = "AnimatedAgent_" + (i + 1);
            instance.transform.position = spawnPositions[i];
        }

        EditorSceneManager.SaveScene(subScene, SubScenePath);
        AssetDatabase.ImportAsset(SubScenePath);

        // перенаправляем subscene в основной сцене 7 практики на новую копию practice7subscene
        var mainScene = EditorSceneManager.OpenScene(MainScenePath, OpenSceneMode.Single);
        foreach (var root in mainScene.GetRootGameObjects())
        {
            foreach (var link in root.GetComponentsInChildren<SubScene>(true))
            {
                link.SceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(SubScenePath);
                link.gameObject.name = "Practice7SubScene";
                EditorUtility.SetDirty(link);
            }
        }

        EditorSceneManager.SaveScene(mainScene, MainScenePath);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("PRACTICE7_SCENE_CREATED " + MainScenePath);
    }

    static void ConfigureModelImportSettings()
    {
        var importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
        if (importer == null)
            throw new System.InvalidOperationException("Model FBX not found at " + ModelPath);

        bool dirty = false;
        if (!importer.optimizeGameObjects)
        {
            importer.optimizeGameObjects = true;
            dirty = true;
        }
        if (importer.animationCompression != ModelImporterAnimationCompression.Off)
        {
            importer.animationCompression = ModelImporterAnimationCompression.Off;
            dirty = true;
        }
        if (dirty)
        {
            importer.SaveAndReimport();
        }
    }

    static Material CreateSkinnedMaterial()
    {
        AssetDatabase.ImportAsset(ShaderPath, ImportAssetOptions.ForceUpdate);
        Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
        if (shader == null)
            throw new System.InvalidOperationException("ShaderGraph failed to load at " + ShaderPath);

        Texture2D palette = AssetDatabase.LoadAssetAtPath<Texture2D>(TexturePath);
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, MaterialPath);
        }
        else
        {
            mat.shader = shader;
        }

        if (palette != null && mat.HasProperty("_BaseMap"))
        {
            mat.SetTexture("_BaseMap", palette);
        }

        EditorUtility.SetDirty(mat);
        AssetDatabase.SaveAssets();
        return mat;
    }

    static GameObject CreateAnimatedUnitPrefab(Material charMaterial)
    {
        GameObject modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        if (modelAsset == null)
            throw new System.InvalidOperationException("Model prefab not found at " + ModelPath);

        AnimationClip runClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(RunClipPath);
        AnimationClip idleClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(IdleClipPath);
        AnimationClip attackClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(AttackClipPath);
        if (runClip == null || idleClip == null || attackClip == null)
            throw new System.InvalidOperationException("Animation clips not found in " + PackRoot + "/Animations");

        GameObject temp = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset);
        PrefabUtility.UnpackPrefabInstance(temp, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        temp.name = "Pr7AnimatedUnit";
        temp.transform.position = Vector3.zero;
        temp.transform.rotation = Quaternion.identity;
        temp.transform.localScale = new Vector3(0.8f, 0.8f, 0.8f);

        // назначаем наш материал с latios vertex skinning на все skinnedmeshrenderer модели
        foreach (var smr in temp.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            var mats = new Material[Mathf.Max(1, smr.sharedMaterials.Length)];
            for (int i = 0; i < mats.Length; i++) mats[i] = charMaterial;
            smr.sharedMaterials = mats;
        }

        // настраиваем animator без контроллера только для запекания скелета и клипов в latios
        Animator animator = temp.GetComponent<Animator>();
        if (animator == null) animator = temp.AddComponent<Animator>();
        animator.runtimeAnimatorController = null;
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        // добавляем настройки движения и стейт машины из 6 практики
        var unitAuth = temp.AddComponent<Practice6UnitAuthoring>();
        unitAuth.speed = 4.5f;
        unitAuth.stoppingDistance = 1.35f;
        unitAuth.maxStamina = 20f;
        unitAuth.staminaDrainRate = 8f;
        unitAuth.staminaRecoveryRate = 10f;
        unitAuth.attackInterval = 0.65f;

        // добавляем единый компонент запекания 3 клипов 0 бег 1 отдых 2 действие у цели
        var clipsAuth = temp.AddComponent<AnimationClipsAuthoring>();
        clipsAuth.animationSpeed = 1f;
        clipsAuth.clips = new List<AnimationClip> { runClip, idleClip, attackClip };

        GameObject saved = PrefabUtility.SaveAsPrefabAsset(temp, UnitPrefabPath);
        Object.DestroyImmediate(temp);
        return saved;
    }
}
