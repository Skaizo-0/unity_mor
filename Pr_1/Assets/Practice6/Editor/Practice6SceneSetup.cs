using System.IO;
using Unity.Scenes;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

// редакторский инструмент собирает отдельную сцену и subscene шестой практики с лабиринтом префабом агента и камерой
[InitializeOnLoad]
public static class Practice6SceneSetup
{
    public const string RootDir = "Assets/Practice6";
    public const string ScenesDir = "Assets/Practice6/Scenes";
    public const string PrefabsDir = "Assets/Practice6/Prefabs";
    public const string MaterialsDir = "Assets/Practice6/Materials";
    public const string MainScenePath = "Assets/Practice6/Scenes/Practice6Scene.unity";
    public const string SubScenePath = "Assets/Practice6/Scenes/Practice6SubScene.unity";
    public const string UnitPrefabPath = "Assets/Practice6/Prefabs/Pr6Unit.prefab";

    // при перезагрузке скриптов в редакторе один раз пересобирает сцену если у старого префаба была потеряна ссылка на скрипт
    static Practice6SceneSetup()
    {
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || Application.isBatchMode) return;
            if (!File.Exists(UnitPrefabPath)) return;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(UnitPrefabPath);
            if (prefab != null && prefab.GetComponent<Practice6UnitAuthoring>() == null)
            {
                Rebuild();
            }
        };
    }

    // открывает готовую сцену шестой практики либо создает ее с нуля если файлы еще отсутствуют
    [MenuItem("Tools/Practice 6/Create or open scene")]
    public static void BuildOrOpen()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        // если сцена уже существует проверяем что у префаба не потерялась ссылка на скрипт иначе пересобираем сцену
        if (File.Exists(MainScenePath) && File.Exists(SubScenePath))
        {
            var existingPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(UnitPrefabPath);
            if (existingPrefab != null && existingPrefab.GetComponent<Practice6UnitAuthoring>() != null)
            {
                EditorSceneManager.OpenScene(MainScenePath);
                return;
            }
        }
        Rebuild();
    }

    // принудительно пересобирает ресурсы префаб subscene и основную сцену шестой практики доступен и через batchmode
    [MenuItem("Tools/Practice 6/Rebuild scene from scratch")]
    public static void Rebuild()
    {
        Directory.CreateDirectory(ScenesDir);
        Directory.CreateDirectory(PrefabsDir);
        Directory.CreateDirectory(MaterialsDir);
        AssetDatabase.Refresh();

        // создаем отдельные материалы urp чтобы шестая практика не меняла материалы предыдущих практик
        Material floorMat = CreateOrUpdateMaterial(MaterialsDir + "/Pr6Floor.mat", new Color(0.16f, 0.19f, 0.24f, 1f));
        Material wallMat = CreateOrUpdateMaterial(MaterialsDir + "/Pr6Wall.mat", new Color(0.76f, 0.78f, 0.84f, 1f));
        Material swampMat = CreateOrUpdateMaterial(MaterialsDir + "/Pr6Swamp.mat", new Color(0.22f, 0.42f, 0.18f, 1f));
        Material targetMat = CreateOrUpdateMaterial(MaterialsDir + "/Pr6Target.mat", new Color(0.95f, 0.32f, 0.45f, 1f));
        Material unitMat = CreateOrUpdateMaterial(MaterialsDir + "/Pr6Unit.mat", new Color(0.2f, 0.75f, 0.98f, 1f));

        // создаем префаб агента со сферическим мешем и запеканием трех enableable состояний стейт машины
        GameObject unitPrefab = CreateUnitPrefab(unitMat);

        // собираем и сохраняем subscene с полом стенами болотом целью сеткой flow field и стартовыми агентами
        var subScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        PopulateSubScene(floorMat, wallMat, swampMat, targetMat, unitPrefab);
        EditorSceneManager.SaveScene(subScene, SubScenePath);
        AssetDatabase.ImportAsset(SubScenePath);

        // собираем основную сцену с верхней камерой светом ссылкой на subscene и панелью управления
        var mainScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        PopulateMainScene();
        EditorSceneManager.SaveScene(mainScene, MainScenePath);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("PRACTICE6_SCENE_CREATED " + MainScenePath);
    }

    // создает или обновляет материал на шейдере urp lit для корректного рендера через entities graphics
    static Material CreateOrUpdateMaterial(string assetPath, Color baseColor)
    {
        Material existing = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
        {
            Material fallbackSource = AssetDatabase.LoadAssetAtPath<Material>("Assets/Practice4/Materials/Floor.mat");
            if (fallbackSource != null) shader = fallbackSource.shader;
        }

        if (existing == null)
        {
            existing = new Material(shader);
            AssetDatabase.CreateAsset(existing, assetPath);
        }
        else if (shader != null)
        {
            existing.shader = shader;
        }

        if (existing.HasProperty("_BaseColor")) existing.SetColor("_BaseColor", baseColor);
        if (existing.HasProperty("_Color")) existing.SetColor("_Color", baseColor);
        EditorUtility.SetDirty(existing);
        return existing;
    }

    // формирует префаб агента без старого unityengine коллайдера чтобы его запекал только наш baker
    static GameObject CreateUnitPrefab(Material unitMat)
    {
        GameObject temp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        temp.name = "Pr6Unit";
        // удаляем стандартный коллайдер так как движение агентов идет по векторам навигационной сетки
        Object.DestroyImmediate(temp.GetComponent<Collider>());
        temp.transform.localScale = new Vector3(0.8f, 0.8f, 0.8f);
        temp.GetComponent<MeshRenderer>().sharedMaterial = unitMat;

        var authoring = temp.AddComponent<Practice6UnitAuthoring>();
        authoring.speed = 4.5f;
        authoring.stoppingDistance = 1.35f;
        authoring.maxStamina = 20f;
        authoring.staminaDrainRate = 8f;
        authoring.staminaRecoveryRate = 10f;
        authoring.attackInterval = 0.65f;

        GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(temp, UnitPrefabPath);
        Object.DestroyImmediate(temp);
        return savedPrefab;
    }

    // наполняет subscene геометрией лабиринта зоной болота общей целью и стартовой группой агентов
    static void PopulateSubScene(
        Material floorMat,
        Material wallMat,
        Material swampMat,
        Material targetMat,
        GameObject unitPrefab)
    {
        // создаем сплошную площадку пола 24 на 24 метра под размер навигационной сетки
        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "Floor_24x24";
        Object.DestroyImmediate(floor.GetComponent<Collider>());
        floor.transform.position = new Vector3(0f, -0.25f, 0f);
        floor.transform.localScale = new Vector3(24f, 0.5f, 24f);
        floor.GetComponent<MeshRenderer>().sharedMaterial = floorMat;

        // создаем две длинные встречные стены образующие змейку чтобы прямой путь к цели был перекрыт
        CreateObstacleObject(
            "Wall_LeftBarrier",
            new Vector3(-4f, 1f, -4f),
            new Vector3(2f, 2f, 16f),
            Practice6ObstacleAuthoring.SurfaceKind.WallObstacle,
            wallMat);

        CreateObstacleObject(
            "Wall_RightBarrier",
            new Vector3(4f, 1f, 4f),
            new Vector3(2f, 2f, 16f),
            Practice6ObstacleAuthoring.SurfaceKind.WallObstacle,
            wallMat);

        // добавляем поперечный блок справа снизу чтобы при смене позиции цели маршруты тоже огибали укрытие
        CreateObstacleObject(
            "Wall_SideBlock",
            new Vector3(8.5f, 1f, -1f),
            new Vector3(5f, 2f, 2f),
            Practice6ObstacleAuthoring.SurfaceKind.WallObstacle,
            wallMat);

        // добавляем участок болота в центральном проходе с удвоенной ценой перехода по методичке
        CreateSwampObject(
            "Swamp_SlowSurface",
            new Vector3(0f, 0.5f, 0f),
            new Vector3(4f, 1f, 4f),
            swampMat);

        // размещаем общую цель за правой стеной
        GameObject target = GameObject.CreatePrimitive(PrimitiveType.Cube);
        target.name = "Target";
        Object.DestroyImmediate(target.GetComponent<Collider>());
        target.transform.position = new Vector3(9f, 0.6f, 7f);
        target.transform.localScale = new Vector3(1.2f, 1.2f, 1.2f);
        target.GetComponent<MeshRenderer>().sharedMaterial = targetMat;
        target.AddComponent<Practice6TargetAuthoring>();

        // создаем объект конфигурации навигационной сетки 24x24 с шагом 1 метр
        GameObject gridObj = new GameObject("Practice6_FlowFieldGrid");
        var gridAuthoring = gridObj.AddComponent<Practice6GridAuthoring>();
        gridAuthoring.origin = new Vector2(-12f, -12f);
        gridAuthoring.width = 24;
        gridAuthoring.height = 24;
        gridAuthoring.cellSize = 1f;
        gridAuthoring.unitPrefab = unitPrefab;
        gridAuthoring.seed = 2026u;

        // расставляем 4 стартовых агентов в левом нижнем углу чтобы сразу после запуска было видно обход стен и смену стейтов
        Vector3[] startPositions =
        {
            new Vector3(-9.5f, 0.5f, -8.5f),
            new Vector3(-8.2f, 0.5f, -7.2f),
            new Vector3(-10.2f, 0.5f, -6.5f),
            new Vector3(-8.8f, 0.5f, -9.5f)
        };

        for (int i = 0; i < startPositions.Length; i++)
        {
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(unitPrefab);
            instance.name = "Agent_" + (i + 1);
            instance.transform.position = startPositions[i];
        }
    }

    // создает корневой объект препятствия с единичным масштабом для точного boxcollider и дочерним мешем нужного размера
    static void CreateObstacleObject(
        string name,
        Vector3 position,
        Vector3 size,
        Practice6ObstacleAuthoring.SurfaceKind kind,
        Material mat)
    {
        GameObject root = new GameObject(name);
        root.transform.position = position;
        root.transform.localScale = Vector3.one;

        var authoring = root.AddComponent<Practice6ObstacleAuthoring>();
        authoring.kind = kind;
        authoring.boxSize = size;

        GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
        visual.name = "Visual";
        Object.DestroyImmediate(visual.GetComponent<Collider>());
        visual.transform.SetParent(root.transform, false);
        visual.transform.localPosition = Vector3.zero;
        visual.transform.localScale = size;
        visual.GetComponent<MeshRenderer>().sharedMaterial = mat;
    }

    // создает участок замедляющего болота где физический объем проверяется checkbox а плоский меш лежит на полу
    static void CreateSwampObject(string name, Vector3 position, Vector3 boxSize, Material mat)
    {
        GameObject root = new GameObject(name);
        root.transform.position = position;
        root.transform.localScale = Vector3.one;

        var authoring = root.AddComponent<Practice6ObstacleAuthoring>();
        authoring.kind = Practice6ObstacleAuthoring.SurfaceKind.SwampSlowSurface;
        authoring.boxSize = boxSize;

        GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
        visual.name = "SwampVisual";
        Object.DestroyImmediate(visual.GetComponent<Collider>());
        visual.transform.SetParent(root.transform, false);
        visual.transform.localPosition = new Vector3(0f, -0.46f, 0f);
        visual.transform.localScale = new Vector3(boxSize.x, 0.08f, boxSize.z);
        visual.GetComponent<MeshRenderer>().sharedMaterial = mat;
    }

    // настраивает камеру сверху под углом направленный свет интерфейс и привязывает созданную subscene
    static void PopulateMainScene()
    {
        // ставим камеру так чтобы ось +x смотрела вправо а +z вверх экрана для точного совпадения со стрелками flow field
        GameObject camObj = new GameObject("Main Camera");
        camObj.tag = "MainCamera";
        var cam = camObj.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.06f, 0.08f, 0.12f, 1f);
        cam.fieldOfView = 56f;
        camObj.AddComponent<AudioListener>();
        camObj.AddComponent<UniversalAdditionalCameraData>();
        camObj.transform.position = new Vector3(0f, 25f, -14f);
        camObj.transform.LookAt(new Vector3(0f, 0f, -1f));

        // добавляем источник направленного освещения сцены
        GameObject lightObj = new GameObject("Directional Light");
        var light = lightObj.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.35f;
        light.color = new Color(1f, 0.98f, 0.94f, 1f);
        lightObj.AddComponent<UniversalAdditionalLightData>();
        lightObj.transform.rotation = Quaternion.Euler(52f, -30f, 0f);

        // подключаем компонент интерфейса шестой практики
        GameObject uiObj = new GameObject("Practice6_UI");
        uiObj.AddComponent<Practice6UI>();

        // подключаем ссылку на только что сохраненную subscene с автозагрузкой
        GameObject subObj = new GameObject("Practice6SubScene");
        var subComponent = subObj.AddComponent<SubScene>();
        subComponent.AutoLoadScene = true;
        subComponent.SceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(SubScenePath);
    }
}
