using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;

// управляемый интерфейс показывает текущие enableable состояния агентов стрелки flow field и передает команды в ecs
public class Practice6UI : MonoBehaviour
{
    // закешированный мир которому принадлежит запрос синглтона команд
    World cachedWorld;
    // запрос к единственному компоненту команд шестой практики
    EntityQuery commandQuery;
    // флаг владения созданным запросом для корректного освобождения памяти
    bool hasQuery;
    // переключатель отображения стрелок поля направлений прямо поверх пола
    public bool showFlowFieldInGame = true;
    // переключатель отображения компактных подписей и полосок стамины над агентами
    public bool showUnitLabels = true;

    // кешированные стили для аккуратного читаемого интерфейса
    GUIStyle labelStyle;
    GUIStyle buttonStyle;
    GUIStyle toggleStyle;
    GUIStyle badgeStyle;
    GUIStyle arrowStyle;

    // инициализирует стили текста один раз внутри ongui
    void EnsureStyles()
    {
        if (labelStyle != null) return;

        labelStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 14,
            fontStyle = FontStyle.Bold,
            wordWrap = false,
            alignment = TextAnchor.MiddleLeft
        };
        labelStyle.normal.textColor = Color.white;

        buttonStyle = new GUIStyle(GUI.skin.button)
        {
            fontSize = 14,
            fontStyle = FontStyle.Bold
        };

        toggleStyle = new GUIStyle(GUI.skin.toggle)
        {
            fontSize = 13
        };
        toggleStyle.normal.textColor = Color.white;

        badgeStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 11,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter
        };

        arrowStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 14,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter
        };
    }

    // проверяет готовность мира ecs и наличие единственной сущности команд
    bool EnsureReady()
    {
        var current = World.DefaultGameObjectInjectionWorld;
        if (current == null || !current.IsCreated) return false;

        // пересоздаем запрос если он еще не создан или изменился активный мир после перезапуска play
        if (!hasQuery || cachedWorld != current)
        {
            ReleaseQuery();
            cachedWorld = current;
            commandQuery = cachedWorld.EntityManager.CreateEntityQuery(typeof(Practice6Commands));
            hasQuery = true;
        }

        return commandQuery.CalculateEntityCount() == 1;
    }

    // отправляет запрос на создание группы новых агентов через компонент команд
    public void RequestSpawn(int amount = 3)
    {
        if (!EnsureReady()) return;
        var em = cachedWorld.EntityManager;
        Entity entity = commandQuery.GetSingletonEntity();
        var commands = em.GetComponentData<Practice6Commands>(entity);
        commands.SpawnRequests += Mathf.Max(1, amount);
        em.SetComponentData(entity, commands);
    }

    // отправляет запрос на перенос цели в другой угол локации для перестроения flow field и переключения стейтов
    public void RequestCycleTarget()
    {
        if (!EnsureReady()) return;
        var em = cachedWorld.EntityManager;
        Entity entity = commandQuery.GetSingletonEntity();
        var commands = em.GetComponentData<Practice6Commands>(entity);
        commands.CycleTargetPosition = true;
        em.SetComponentData(entity, commands);
    }

    void OnGUI()
    {
        EnsureStyles();
        bool ready = EnsureReady();

        // сначала рисуем стрелки поля и подписи над агентами чтобы панель управления оставалась поверх них
        if (ready)
        {
            if (showFlowFieldInGame) DrawFlowFieldOverlay();
            if (showUnitLabels) DrawUnitsOverlay();
        }

        float panelWidth = Mathf.Min(300f, Screen.width - 24f);
        float panelHeight = 202f;
        Rect boxRect = new Rect(12f, 12f, panelWidth, panelHeight);
        GUI.Box(boxRect, GUIContent.none);

        Rect innerRect = new Rect(boxRect.x + 12f, boxRect.y + 10f, boxRect.width - 24f, boxRect.height - 20f);
        GUILayout.BeginArea(innerRect);

        if (ready)
        {
            var em = cachedWorld.EntityManager;
            // синхронизируем чтение перед подсчетом состояний на главном потоке
            em.CompleteAllTrackedJobs();

            using var unitsQuery = em.CreateEntityQuery(typeof(Pr6UnitTag));
            using var units = unitsQuery.ToEntityArray(Allocator.Temp);

            int moveCount = 0;
            int restCount = 0;
            int attackCount = 0;

            foreach (Entity u in units)
            {
                if (em.IsComponentEnabled<UnitMoveToTargetState>(u)) moveCount++;
                else if (em.IsComponentEnabled<UnitRestState>(u)) restCount++;
                else if (em.IsComponentEnabled<UnitAttackState>(u)) attackCount++;
            }

            GUILayout.Label($"Бег: {moveCount}  |  Отдых: {restCount}  |  Атака: {attackCount}", labelStyle, GUILayout.Height(24));
            GUILayout.Space(6);

            if (GUILayout.Button("Добавить агентов (+3)", buttonStyle, GUILayout.Height(36)))
            {
                RequestSpawn(3);
            }

            GUILayout.Space(5);

            if (GUILayout.Button("Переместить цель", buttonStyle, GUILayout.Height(36)))
            {
                RequestCycleTarget();
            }

            GUILayout.Space(6);
            showFlowFieldInGame = GUILayout.Toggle(showFlowFieldInGame, " Стрелки пути", toggleStyle);
            showUnitLabels = GUILayout.Toggle(showUnitLabels, " Подписи над юнитами", toggleStyle);
        }
        else
        {
            GUILayout.Label("Загрузка сцены ECS...", labelStyle);
        }

        GUILayout.EndArea();
    }

    // рисует над каждым агентом компактную полоску выносливости и его текущее активное состояние
    void DrawUnitsOverlay()
    {
        Camera cam = Camera.main;
        if (cam == null) return;

        var em = cachedWorld.EntityManager;
        em.CompleteAllTrackedJobs();

        using var query = em.CreateEntityQuery(
            typeof(Pr6UnitTag),
            typeof(LocalTransform),
            typeof(Pr6StaminaData));
        using var entities = query.ToEntityArray(Allocator.Temp);

        Color prevColor = GUI.color;

        foreach (Entity unit in entities)
        {
            float3 pos = em.GetComponentData<LocalTransform>(unit).Position;
            // поднимаем компактную подпись выше головы персонажа чтобы она не перекрывала 3d модель
            float heightOffset = em.HasComponent<UnitAnimationState>(unit) ? 2.25f : 1.15f;
            Vector3 screenPos = cam.WorldToScreenPoint(new Vector3(pos.x, pos.y + heightOffset, pos.z));
            if (screenPos.z <= 0f || screenPos.x < 0f || screenPos.x > Screen.width || screenPos.y < 0f || screenPos.y > Screen.height)
            {
                continue;
            }

            var stamina = em.GetComponentData<Pr6StaminaData>(unit);

            // проверяем какой из трех enableable тегов стейт машины сейчас включен
            bool isMove = em.IsComponentEnabled<UnitMoveToTargetState>(unit);
            bool isRest = em.IsComponentEnabled<UnitRestState>(unit);
            bool isAttack = em.IsComponentEnabled<UnitAttackState>(unit);

            string stateText = isMove ? "Бег" : isRest ? "Отдых" : isAttack ? "Атака" : "";
            Color barColor = isMove ? Color.cyan : isRest ? Color.yellow : new Color(1f, 0.45f, 0.2f, 1f);

            float ratio = stamina.Max > 0f ? Mathf.Clamp01(stamina.Current / stamina.Max) : 0f;
            Rect barRect = new Rect(screenPos.x - 22f, Screen.height - screenPos.y, 44f, 5f);

            GUI.color = new Color(0.08f, 0.08f, 0.08f, 0.85f);
            GUI.DrawTexture(barRect, Texture2D.whiteTexture);

            GUI.color = barColor;
            GUI.DrawTexture(new Rect(barRect.x + 1f, barRect.y + 1f, 42f * ratio, 3f), Texture2D.whiteTexture);

            badgeStyle.normal.textColor = barColor;
            GUI.color = Color.white;
            GUI.Label(new Rect(barRect.x - 10f, barRect.y - 16f, 64f, 16f), stateText, badgeStyle);
        }

        GUI.color = prevColor;
    }

    // отображает направления оптимального пути в проходимых клетках сетки прямо в окне камеры
    void DrawFlowFieldOverlay()
    {
        Camera cam = Camera.main;
        if (cam == null) return;

        var em = cachedWorld.EntityManager;
        em.CompleteAllTrackedJobs();

        using var gridQuery = em.CreateEntityQuery(typeof(FlowFieldGridData));
        if (gridQuery.CalculateEntityCount() != 1) return;

        Entity gridEntity = gridQuery.GetSingletonEntity();
        FlowFieldGridData grid = em.GetComponentData<FlowFieldGridData>(gridEntity);
        if (!grid.IsFieldBuilt) return;

        DynamicBuffer<FlowFieldCell> cells = em.GetBuffer<FlowFieldCell>(gridEntity);
        Color prevColor = GUI.color;

        // выводим стрелки в каждую вторую клетку чтобы сетка читалась легко и не перегружала экран
        for (int z = 0; z < grid.Height; z += 2)
        {
            for (int x = 0; x < grid.Width; x += 2)
            {
                int2 coord = new int2(x, z);
                FlowFieldCell cell = cells[FlowFieldGridHelper.ToFlatIndex(coord, grid.Width)];
                if (!cell.Walkable || cell.BestCost == int.MaxValue) continue;

                float3 worldCenter = FlowFieldGridHelper.CellToWorldCenter(coord, in grid, 0.08f);
                Vector3 sp = cam.WorldToScreenPoint(new Vector3(worldCenter.x, worldCenter.y, worldCenter.z));
                if (sp.z <= 0f || sp.x < 0f || sp.x > Screen.width || sp.y < 0f || sp.y > Screen.height) continue;

                string symbol = cell.BestCost == 0 ? "★" : DirectionToArrow(cell.Direction);
                arrowStyle.normal.textColor = cell.BestCost == 0
                    ? Color.magenta
                    : cell.CostMultiplier > 1
                        ? new Color(0.55f, 1f, 0.35f, 0.9f)
                        : new Color(0.8f, 0.92f, 1f, 0.7f);

                GUI.Label(new Rect(sp.x - 12f, Screen.height - sp.y - 12f, 26f, 24f), symbol, arrowStyle);
            }
        }

        GUI.color = prevColor;
    }

    // дополнительно рисует гизмо клеток и векторов направлений в окне scene редактора
    void OnDrawGizmos()
    {
        var current = World.DefaultGameObjectInjectionWorld;
        if (current == null || !current.IsCreated) return;

        var em = current.EntityManager;
        using var gridQuery = em.CreateEntityQuery(typeof(FlowFieldGridData));
        if (gridQuery.CalculateEntityCount() != 1) return;

        em.CompleteAllTrackedJobs();
        Entity gridEntity = gridQuery.GetSingletonEntity();
        FlowFieldGridData grid = em.GetComponentData<FlowFieldGridData>(gridEntity);
        if (!grid.IsFieldBuilt) return;

        DynamicBuffer<FlowFieldCell> cells = em.GetBuffer<FlowFieldCell>(gridEntity);

        for (int z = 0; z < grid.Height; z++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                int2 coord = new int2(x, z);
                FlowFieldCell cell = cells[FlowFieldGridHelper.ToFlatIndex(coord, grid.Width)];
                float3 c = FlowFieldGridHelper.CellToWorldCenter(coord, in grid, 0.1f);

                if (!cell.Walkable)
                {
                    Gizmos.color = new Color(1f, 0.2f, 0.2f, 0.35f);
                    Gizmos.DrawCube(c, new Vector3(grid.CellSize * 0.9f, 0.05f, grid.CellSize * 0.9f));
                    continue;
                }

                if (math.lengthsq(cell.Direction) > 0.01f)
                {
                    Gizmos.color = cell.CostMultiplier > 1 ? Color.green : Color.cyan;
                    Vector3 from = new Vector3(c.x, c.y, c.z);
                    Vector3 dir = new Vector3(cell.Direction.x, 0f, cell.Direction.y) * (grid.CellSize * 0.4f);
                    Gizmos.DrawLine(from, from + dir);
                }
            }
        }
    }

    // подбирает символ стрелки по углу двумерного вектора направления клетки
    static string DirectionToArrow(float2 dir)
    {
        if (math.lengthsq(dir) < 0.001f) return "·";
        float angle = math.degrees(math.atan2(dir.y, dir.x));
        if (angle < 0f) angle += 360f;
        int sector = Mathf.RoundToInt(angle / 45f) % 8;
        switch (sector)
        {
            case 0: return "→";
            case 1: return "↗";
            case 2: return "↑";
            case 3: return "↖";
            case 4: return "←";
            case 5: return "↙";
            case 6: return "↓";
            default: return "↘";
        }
    }

    // освобождает нативный запрос при выключении компонента или смене мира
    void ReleaseQuery()
    {
        if (hasQuery && cachedWorld != null && cachedWorld.IsCreated)
        {
            commandQuery.Dispose();
        }
        hasQuery = false;
        cachedWorld = null;
    }

    void OnDisable() => ReleaseQuery();
}
