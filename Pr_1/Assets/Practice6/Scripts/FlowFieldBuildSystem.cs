using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

// вспомогательные константы и функции перевода мировых координат в индексы навигационной сетки
public static class FlowFieldGridHelper
{
    // цена перехода по прямой между соседними клетками равна 10 как предложено в методичке
    public const int StraightCost = 10;
    // цена перехода по диагонали равна 14 что приближает корень из двух в целых числах
    public const int DiagonalCost = 14;

    // возвращает смещение к одному из 8 соседей первые 4 по прямой и следующие 4 по диагонали
    public static int2 GetNeighborOffset(int dirIndex)
    {
        switch (dirIndex)
        {
            case 0: return new int2(0, 1);
            case 1: return new int2(1, 0);
            case 2: return new int2(0, -1);
            case 3: return new int2(-1, 0);
            case 4: return new int2(1, 1);
            case 5: return new int2(1, -1);
            case 6: return new int2(-1, -1);
            default: return new int2(-1, 1);
        }
    }

    // возвращает индекс противоположного направления чтобы проверить разрешен ли переход от соседа к текущей клетке
    public static int GetOppositeDirection(int dirIndex)
    {
        switch (dirIndex)
        {
            case 0: return 2;
            case 1: return 3;
            case 2: return 0;
            case 3: return 1;
            case 4: return 6;
            case 5: return 7;
            case 6: return 4;
            default: return 5;
        }
    }

    // возвращает базовую стоимость шага 10 для первых четырех прямых направлений и 14 для четырех диагональных
    public static int GetStepBaseCost(int dirIndex) => dirIndex < 4 ? StraightCost : DiagonalCost;

    // переводит мировую позицию на плоскости xz в целочисленные координаты клетки сетки
    public static int2 WorldToCell(float3 worldPos, in FlowFieldGridData grid)
    {
        int x = (int)math.floor((worldPos.x - grid.Origin.x) / grid.CellSize);
        int z = (int)math.floor((worldPos.z - grid.Origin.y) / grid.CellSize);
        return new int2(x, z);
    }

    // вычисляет мировой центр указанной клетки на заданной высоте y
    public static float3 CellToWorldCenter(int2 cell, in FlowFieldGridData grid, float y = 0f)
    {
        float worldX = grid.Origin.x + (cell.x + 0.5f) * grid.CellSize;
        float worldZ = grid.Origin.y + (cell.y + 0.5f) * grid.CellSize;
        return new float3(worldX, y, worldZ);
    }

    // проверяет лежит ли пара координат клетки внутри границ навигационной сетки
    public static bool IsInsideGrid(int2 cell, in FlowFieldGridData grid)
    {
        return cell.x >= 0 && cell.x < grid.Width && cell.y >= 0 && cell.y < grid.Height;
    }

    // сворачивает двумерные координаты клетки в линейный индекс буфера flowfieldcell
    public static int ToFlatIndex(int2 cell, int width) => cell.y * width + cell.x;
}

// система строит навигационную сетку через checkbox и boxcast и рассчитывает общее поле направлений flow field
[BurstCompile]
[UpdateInGroup(typeof(SimulationSystemGroup))]
[UpdateAfter(typeof(FixedStepSimulationSystemGroup))]
public partial struct FlowFieldBuildSystem : ISystem
{
    // запрос подсчитывает сколько препятствий и поверхностей должно быть проиндексировано в collisionworld
    EntityQuery obstacleQuery;

    public void OnCreate(ref SystemState state)
    {
        // система работает только в сцене шестой практики где есть метка practice6config
        state.RequireForUpdate<Practice6Config>();
        // для проверки препятствий требуется готовый физический мир unity physics
        state.RequireForUpdate<PhysicsWorldSingleton>();
        // для расчета поля направлений нужна общая цель
        state.RequireForUpdate<Pr6TargetTag>();
        // кешируем запрос статических объектов разметки сетки
        obstacleQuery = state.GetEntityQuery(ComponentType.ReadOnly<Pr6ObstacleTag>());
    }

    [BurstCompile]
    public void OnUpdate(ref SystemState state)
    {
        // получаем сущность с параметрами навигационной сетки и ее динамический буфер клеток
        Entity gridEntity = SystemAPI.GetSingletonEntity<FlowFieldGridData>();
        var gridRW = SystemAPI.GetComponentRW<FlowFieldGridData>(gridEntity);
        DynamicBuffer<FlowFieldCell> cells = SystemAPI.GetBuffer<FlowFieldCell>(gridEntity);

        // берем актуальный collisionworld построенный физическим циклом
        CollisionWorld collisionWorld = SystemAPI.GetSingleton<PhysicsWorldSingleton>().CollisionWorld;
        int expectedObstacles = obstacleQuery.CalculateEntityCount();

        // если физический мир еще не успел проиндексировать коллайдеры стен на старте сцены ждем следующий кадр
        if (!gridRW.ValueRO.IsTopologyBuilt && expectedObstacles > 0 && collisionWorld.NumBodies < expectedObstacles)
        {
            return;
        }

        // один раз сканируем проходимость клеток через checkbox и переходы между соседями через boxcast
        if (!gridRW.ValueRO.IsTopologyBuilt)
        {
            BuildGridTopology(in collisionWorld, in gridRW.ValueRO, ref cells);
            gridRW.ValueRW.IsTopologyBuilt = true;
        }

        // читаем текущую мировую позицию общей цели к которой стремятся все агенты
        Entity targetEntity = SystemAPI.GetSingletonEntity<Pr6TargetTag>();
        float3 targetPos = SystemAPI.GetComponent<LocalTransform>(targetEntity).Position;

        // переводим координаты цели в клетку сетки и ограничиваем ее границами поля
        int2 rawTargetCell = FlowFieldGridHelper.WorldToCell(targetPos, in gridRW.ValueRO);
        int2 clampedTargetCell = math.clamp(
            rawTargetCell,
            new int2(0, 0),
            new int2(gridRW.ValueRO.Width - 1, gridRW.ValueRO.Height - 1));

        // если цель случайно оказалась внутри стены выбираем ближайшую проходимую клетку вокруг нее
        int2 resolvedTargetCell = FindNearestWalkableCell(clampedTargetCell, in gridRW.ValueRO, in cells);

        // если поле уже построено для этой же клетки цели то повторный пересчет не требуется
        if (gridRW.ValueRO.IsFieldBuilt && math.all(resolvedTargetCell == gridRW.ValueRO.LastTargetCell))
        {
            return;
        }

        // запускаем волновой расчет стоимостей и направлений flow field от целевой клетки ко всем остальным
        CalculateFlowField(resolvedTargetCell, in gridRW.ValueRO, ref cells);
        gridRW.ValueRW.LastTargetCell = resolvedTargetCell;
        gridRW.ValueRW.IsFieldBuilt = true;
        gridRW.ValueRW.BuildCount++;
    }

    // размечает проходимость клеток и допустимые переходы между соседями по методичке
    static void BuildGridTopology(in CollisionWorld collisionWorld, in FlowFieldGridData grid, ref DynamicBuffer<FlowFieldCell> cells)
    {
        // фильтр запросов которые ищут твердые непроходимые стены
        var wallFilter = new CollisionFilter
        {
            BelongsTo = Pr6Layers.NavQuery,
            CollidesWith = Pr6Layers.Obstacle,
            GroupIndex = 0
        };
        // фильтр запросов которые определяют клетки неудобной поверхности болота с повышенной ценой входа
        var swampFilter = new CollisionFilter
        {
            BelongsTo = Pr6Layers.NavQuery,
            CollidesWith = Pr6Layers.SlowSurface,
            GroupIndex = 0
        };

        // полуразмер проверочной коробки для самой клетки чуть меньше половины шага сетки чтобы не цеплять соседние клетки
        float halfCheck = grid.CellSize * 0.45f;
        float3 cellBoxHalfExtents = new float3(halfCheck, 0.4f, halfCheck);

        // сначала для каждой клетки проверяем не занята ли она стеной через collisionworld checkbox
        for (int z = 0; z < grid.Height; z++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                int2 coord = new int2(x, z);
                int idx = FlowFieldGridHelper.ToFlatIndex(coord, grid.Width);
                // поднимаем центр проверки на уровень стен над полом
                float3 center = FlowFieldGridHelper.CellToWorldCenter(coord, in grid, 0.6f);

                // если checkbox пересек стену клетка помечается непроходимой
                bool blockedByWall = collisionWorld.CheckBox(center, quaternion.identity, cellBoxHalfExtents, wallFilter);
                // если checkbox пересек зону болота цена входа в такую клетку увеличивается в 2 раза как в примере из методички
                bool inSwamp = !blockedByWall && collisionWorld.CheckBox(center, quaternion.identity, cellBoxHalfExtents, swampFilter);

                cells[idx] = new FlowFieldCell
                {
                    Walkable = !blockedByWall,
                    AllowedNeighborsMask = 0,
                    CostMultiplier = (byte)(inSwamp ? 2 : 1),
                    BestCost = int.MaxValue,
                    Direction = float2.zero
                };
            }
        }

        // полуразмер коробки для boxcast учитывает габарит агента и не позволяет срезать диагональные углы стен
        float castHalf = grid.CellSize * 0.35f;
        float3 castHalfExtents = new float3(castHalf, 0.35f, castHalf);

        // затем для каждой проходимой клетки проверяем все 8 соседних переходов с помощью collisionworld boxcast
        for (int z = 0; z < grid.Height; z++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                int2 current = new int2(x, z);
                int currentIdx = FlowFieldGridHelper.ToFlatIndex(current, grid.Width);
                FlowFieldCell cellData = cells[currentIdx];
                if (!cellData.Walkable) continue;

                float3 fromCenter = FlowFieldGridHelper.CellToWorldCenter(current, in grid, 0.6f);
                byte mask = 0;

                for (int dir = 0; dir < 8; dir++)
                {
                    int2 neighbor = current + FlowFieldGridHelper.GetNeighborOffset(dir);
                    // пропускаем соседей за пределами сетки
                    if (!FlowFieldGridHelper.IsInsideGrid(neighbor, in grid)) continue;

                    int neighborIdx = FlowFieldGridHelper.ToFlatIndex(neighbor, grid.Width);
                    // переход невозможен если соседняя клетка сама по себе непроходима
                    if (!cells[neighborIdx].Walkable) continue;

                    float3 toCenter = FlowFieldGridHelper.CellToWorldCenter(neighbor, in grid, 0.6f);
                    float3 delta = toCenter - fromCenter;
                    float distance = math.length(delta);
                    float3 castDir = delta / distance;

                    // проверяем через boxcast нет ли между двумя проходимыми клетками тонкой перегородки или угла стены
                    bool hitWallBetween = collisionWorld.BoxCast(
                        fromCenter,
                        quaternion.identity,
                        castHalfExtents,
                        castDir,
                        distance,
                        wallFilter);

                    // если путь чист выставляем соответствующий бит в маске разрешенных переходов клетки
                    if (!hitWallBetween)
                    {
                        mask |= (byte)(1 << dir);
                    }
                }

                cellData.AllowedNeighborsMask = mask;
                cells[currentIdx] = cellData;
            }
        }
    }

    // находит ближайшую проходимую клетку если цель поставили прямо на препятствие
    static int2 FindNearestWalkableCell(int2 startCell, in FlowFieldGridData grid, in DynamicBuffer<FlowFieldCell> cells)
    {
        int startIdx = FlowFieldGridHelper.ToFlatIndex(startCell, grid.Width);
        if (cells[startIdx].Walkable) return startCell;

        int2 best = startCell;
        int bestDistSq = int.MaxValue;
        for (int z = 0; z < grid.Height; z++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                int2 candidate = new int2(x, z);
                if (!cells[FlowFieldGridHelper.ToFlatIndex(candidate, grid.Width)].Walkable) continue;
                int2 diff = candidate - startCell;
                int distSq = diff.x * diff.x + diff.y * diff.y;
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    best = candidate;
                }
            }
        }
        return best;
    }

    // реализует шаги 1-7 алгоритма расчета flow field из методички с использованием приоритетной очереди
    static void CalculateFlowField(int2 targetCell, in FlowFieldGridData grid, ref DynamicBuffer<FlowFieldCell> cells)
    {
        int total = grid.Width * grid.Height;

        // шаг 1 у всех клеток сбрасываем стоимость в большое число int maxvalue и обнуляем вектор направления
        for (int i = 0; i < total; i++)
        {
            FlowFieldCell c = cells[i];
            c.BestCost = int.MaxValue;
            c.Direction = float2.zero;
            cells[i] = c;
        }

        int targetIdx = FlowFieldGridHelper.ToFlatIndex(targetCell, grid.Width);
        if (!cells[targetIdx].Walkable) return;

        // целевой клетке устанавливаем стоимость 0 так как агент в ней уже достиг пункта назначения
        FlowFieldCell targetData = cells[targetIdx];
        targetData.BestCost = 0;
        cells[targetIdx] = targetData;

        // шаг 2 создаем временную приоритетную очередь на минимальной куче и добавляем в нее целевую клетку
        var openQueue = new NativeMinHeap(total, Allocator.Temp);
        openQueue.Push(targetIdx, 0);

        // шаг 7 повторяем извлечение и обновление соседей пока приоритетная очередь не опустеет
        while (openQueue.Count > 0)
        {
            // шаг 3 извлекаем из очереди клетку с наименьшей стоимостью пути до цели
            HeapNode currentNode = openQueue.PopMin();
            int currentIdx = currentNode.CellIndex;
            FlowFieldCell currentCell = cells[currentIdx];

            // пропускаем устаревшую запись очереди если до этой клетки уже успели найти еще более дешевый маршрут
            if (currentNode.Cost > currentCell.BestCost) continue;

            int2 currentCoord = new int2(currentIdx % grid.Width, currentIdx / grid.Width);

            // шаг 4 проверяем всех 8 соседей текущей клетки
            for (int dir = 0; dir < 8; dir++)
            {
                int2 neighborCoord = currentCoord + FlowFieldGridHelper.GetNeighborOffset(dir);
                // проверяем находится ли сосед в пределах навигационной сетки
                if (!FlowFieldGridHelper.IsInsideGrid(neighborCoord, in grid)) continue;

                int neighborIdx = FlowFieldGridHelper.ToFlatIndex(neighborCoord, grid.Width);
                FlowFieldCell neighborCell = cells[neighborIdx];
                // пропускаем непроходимые клетки
                if (!neighborCell.Walkable) continue;

                // проверяем разрешен ли непосредственный переход от соседа к текущей клетке по маске boxcast
                int oppositeDir = FlowFieldGridHelper.GetOppositeDirection(dir);
                if ((neighborCell.AllowedNeighborsMask & (1 << oppositeDir)) == 0) continue;

                // шаг 5 рассчитываем стоимость пути от соседа к цели через текущую клетку с учетом множителя поверхности
                int transitionCost = FlowFieldGridHelper.GetStepBaseCost(oppositeDir) * currentCell.CostMultiplier;
                int newCost = currentCell.BestCost + transitionCost;

                // шаг 6 если новая стоимость меньше записанной обновляем цену направление к текущей клетке и кладем соседа в очередь
                if (newCost < neighborCell.BestCost)
                {
                    neighborCell.BestCost = newCost;
                    float2 toCurrent = new float2(currentCoord.x - neighborCoord.x, currentCoord.y - neighborCoord.y);
                    neighborCell.Direction = math.normalizesafe(toCurrent);
                    cells[neighborIdx] = neighborCell;
                    openQueue.Push(neighborIdx, newCost);
                }
            }
        }

        // дополнительно сглаживаем векторы направлений по градиенту цен соседей чтобы агенты шли плавнее по диагоналям
        SmoothDirections(in grid, ref cells);
        openQueue.Dispose();
    }

    // уточняет вектор направления клетки выбирая самого дешевого доступного соседа с учетом цен вокруг
    static void SmoothDirections(in FlowFieldGridData grid, ref DynamicBuffer<FlowFieldCell> cells)
    {
        for (int z = 0; z < grid.Height; z++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                int2 coord = new int2(x, z);
                int idx = FlowFieldGridHelper.ToFlatIndex(coord, grid.Width);
                FlowFieldCell cell = cells[idx];
                // целевую и недостижимые клетки не меняем
                if (!cell.Walkable || cell.BestCost == 0 || cell.BestCost == int.MaxValue) continue;

                int bestNeighborCost = cell.BestCost;
                float2 bestDir = cell.Direction;

                // ищем среди разрешенных переходов клетку с минимальной итоговой ценой до цели
                for (int dir = 0; dir < 8; dir++)
                {
                    if ((cell.AllowedNeighborsMask & (1 << dir)) == 0) continue;
                    int2 offset = FlowFieldGridHelper.GetNeighborOffset(dir);
                    int2 neighborCoord = coord + offset;
                    if (!FlowFieldGridHelper.IsInsideGrid(neighborCoord, in grid)) continue;

                    int neighborCost = cells[FlowFieldGridHelper.ToFlatIndex(neighborCoord, grid.Width)].BestCost;
                    if (neighborCost < bestNeighborCost)
                    {
                        bestNeighborCost = neighborCost;
                        bestDir = math.normalizesafe(new float2(offset.x, offset.y));
                    }
                }

                cell.Direction = bestDir;
                cells[idx] = cell;
            }
        }
    }

    // узел приоритетной очереди хранящий линейный индекс клетки и ее стоимость
    struct HeapNode
    {
        public int CellIndex;
        public int Cost;
    }

    // компактная бинарная минимальная куча на nativelist для работы внутри burst без управляемых аллокаций
    struct NativeMinHeap
    {
        NativeList<HeapNode> items;

        public int Count => items.Length;

        public NativeMinHeap(int initialCapacity, Allocator allocator)
        {
            items = new NativeList<HeapNode>(initialCapacity, allocator);
        }

        // добавляет элемент в конец кучи и поднимает его вверх пока его стоимость меньше родительской
        public void Push(int cellIndex, int cost)
        {
            items.Add(new HeapNode { CellIndex = cellIndex, Cost = cost });
            int child = items.Length - 1;
            while (child > 0)
            {
                int parent = (child - 1) >> 1;
                if (items[child].Cost >= items[parent].Cost) break;
                HeapNode tmp = items[parent];
                items[parent] = items[child];
                items[child] = tmp;
                child = parent;
            }
        }

        // извлекает корневой узел с минимальной стоимостью и восстанавливает порядок бинарной кучи сверху вниз
        public HeapNode PopMin()
        {
            HeapNode root = items[0];
            int lastIndex = items.Length - 1;
            items[0] = items[lastIndex];
            items.RemoveAtSwapBack(lastIndex);

            int parent = 0;
            int count = items.Length;
            while (true)
            {
                int left = (parent << 1) + 1;
                if (left >= count) break;
                int right = left + 1;
                int smallest = (right < count && items[right].Cost < items[left].Cost) ? right : left;
                if (items[parent].Cost <= items[smallest].Cost) break;
                HeapNode tmp = items[parent];
                items[parent] = items[smallest];
                items[smallest] = tmp;
                parent = smallest;
            }

            return root;
        }

        public void Dispose()
        {
            if (items.IsCreated) items.Dispose();
        }
    }
}
