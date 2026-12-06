using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using UnityEngine;

// компонент редактора запекает конфигурацию навигационной сетки буфер клеток и синглтон команд шестой практики
public class Practice6GridAuthoring : MonoBehaviour
{
    // левый нижний угол сетки на плоскости xz
    public Vector2 origin = new Vector2(-12f, -12f);
    // ширина сетки в клетках
    public int width = 24;
    // высота сетки в клетках
    public int height = 24;
    // размер стороны одной клетки в метрах
    public float cellSize = 1f;
    // ссылка на префаб агента для спавна подкрепления кнопкой интерфейса
    public GameObject unitPrefab;
    // зерно генератора случайных чисел для воспроизводимого спавна
    public uint seed = 2026u;

    class GridBaker : Baker<Practice6GridAuthoring>
    {
        public override void Bake(Practice6GridAuthoring authoring)
        {
            // сущности конфигурации не нужна позиция в мире поэтому берем transformusageflags none
            Entity entity = GetEntity(TransformUsageFlags.None);
            // добавляем метку шестой практики чтобы изолировать наши системы от остальных сцен
            AddComponent<Practice6Config>(entity);
            // добавляем стандартный шаг физики чтобы мир unity physics гарантированно строил collisionworld со стенами
            AddComponent(entity, PhysicsStep.Default);
            // берем безопасные размеры сетки не меньше одной клетки по каждой оси
            int safeWidth = math.max(1, authoring.width);
            int safeHeight = math.max(1, authoring.height);
            // сохраняем настройки сетки а lasttargetcell ставим в заведомо несуществующую клетку чтобы сразу запустить первый расчет
            AddComponent(entity, new FlowFieldGridData
            {
                Origin = new float2(authoring.origin.x, authoring.origin.y),
                Width = safeWidth,
                Height = safeHeight,
                CellSize = math.max(0.25f, authoring.cellSize),
                LastTargetCell = new int2(-1, -1),
                IsTopologyBuilt = false,
                IsFieldBuilt = false,
                BuildCount = 0
            });
            // создаем динамический буфер клеток прямо на сущности сетки и заранее заполняем его пустыми клетками
            var buffer = AddBuffer<FlowFieldCell>(entity);
            int totalCells = safeWidth * safeHeight;
            // изменяем длину буфера под полное число клеток сетки
            buffer.ResizeUninitialized(totalCells);
            for (int i = 0; i < totalCells; i++)
            {
                // до проверки физического мира считаем клетки проходимыми с ценой int maxvalue как указано в шаге 1 алгоритма flow field
                buffer[i] = new FlowFieldCell
                {
                    Walkable = true,
                    AllowedNeighborsMask = 0,
                    CostMultiplier = 1,
                    BestCost = int.MaxValue,
                    Direction = float2.zero
                };
            }
            // запекаем ссылку на префаб агента если он назначен в инспекторе
            Entity prefabEntity = authoring.unitPrefab != null
                ? GetEntity(authoring.unitPrefab, TransformUsageFlags.Dynamic)
                : Entity.Null;
            // добавляем синглтон команд интерфейса с ненулевым начальным состоянием random
            AddComponent(entity, new Practice6Commands
            {
                UnitPrefab = prefabEntity,
                Random = new Unity.Mathematics.Random(authoring.seed == 0u ? 1u : authoring.seed)
            });
        }
    }
}
