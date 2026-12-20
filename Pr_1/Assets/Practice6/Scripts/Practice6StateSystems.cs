using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

// система состояния движения обрабатывает только те сущности у которых сейчас включен тег unitmovetotargetstate
[BurstCompile]
[UpdateInGroup(typeof(SimulationSystemGroup))]
[UpdateAfter(typeof(FlowFieldBuildSystem))]
public partial struct UnitMoveStateSystem : ISystem
{
    // кешированный запрос позиций всех агентов для мягкого расталкивания без гонок данных
    EntityQuery m_allUnitsQuery;

    public void OnCreate(ref SystemState state)
    {
        // запускаем систему только в сцене шестой практики при наличии сетки и общей цели
        state.RequireForUpdate<Practice6Config>();
        state.RequireForUpdate<FlowFieldGridData>();
        state.RequireForUpdate<Pr6TargetTag>();

        m_allUnitsQuery = state.GetEntityQuery(
            ComponentType.ReadOnly<Pr6UnitTag>(),
            ComponentType.ReadOnly<LocalTransform>());
    }

    [BurstCompile]
    public void OnUpdate(ref SystemState state)
    {
        // получаем сущность навигационной сетки и проверяем что поле направлений уже рассчитано
        Entity gridEntity = SystemAPI.GetSingletonEntity<FlowFieldGridData>();
        FlowFieldGridData gridData = SystemAPI.GetComponent<FlowFieldGridData>(gridEntity);
        if (!gridData.IsFieldBuilt) return;

        // считываем мировую позицию общей цели для проверки достижения радиуса атаки
        Entity targetEntity = SystemAPI.GetSingletonEntity<Pr6TargetTag>();
        float3 targetPos = SystemAPI.GetComponent<LocalTransform>(targetEntity).Position;

        // делаем снимок позиций всех агентов только для чтения чтобы параллельная джоба могла безопасно их расталкивать
        NativeArray<LocalTransform> allUnitTransforms = m_allUnitsQuery.ToComponentDataArray<LocalTransform>(state.WorldUpdateAllocator);

        // подготавливаем параллельную burst джобу состояния бега и передаем таблицы остальных состояний для переключения
        var job = new UnitMoveStateJob
        {
            RestStateLookup = SystemAPI.GetComponentLookup<UnitRestState>(false),
            AttackStateLookup = SystemAPI.GetComponentLookup<UnitAttackState>(false),
            GridCellsLookup = SystemAPI.GetBufferLookup<FlowFieldCell>(true),
            AllUnitTransforms = allUnitTransforms,
            GridEntity = gridEntity,
            GridData = gridData,
            TargetPosition = targetPos,
            SeparationRadius = 1.05f,
            DeltaTime = SystemAPI.Time.DeltaTime
        };

        // планируем параллельную обработку чанков по рабочим потокам каждый поток меняет биты только своих сущностей в своем чанке
        state.Dependency = job.ScheduleParallel(state.Dependency);
    }
}

// параллельная джоба состояния движения идет по векторам flow field расходует выносливость и переключает состояние в отдых или атаку
[BurstCompile]
[WithAll(typeof(Pr6UnitTag))]
public partial struct UnitMoveStateJob : IJobEntity
{
    // атрибут разрешает запись в таблицы соседних тегов состояний внутри scheduleparallel так как каждый поток меняет только текущий entity своего чанка
    [NativeDisableParallelForRestriction] public ComponentLookup<UnitRestState> RestStateLookup;
    [NativeDisableParallelForRestriction] public ComponentLookup<UnitAttackState> AttackStateLookup;
    // буфер клеток поля направлений передается только для чтения поэтому безопасно читается всеми потоками
    [ReadOnly] public BufferLookup<FlowFieldCell> GridCellsLookup;
    // снимок позиций всех агентов открыт только для чтения и нужен для мягкого расталкивания в толпе
    [ReadOnly] public NativeArray<LocalTransform> AllUnitTransforms;
    public Entity GridEntity;
    public FlowFieldGridData GridData;
    public float3 TargetPosition;
    public float SeparationRadius;
    public float DeltaTime;

    // параметр enabledrefrw гарантирует что метод сработает только для агентов с включенным unitmovetotargetstate
    void Execute(
        Entity entity,
        EnabledRefRW<UnitMoveToTargetState> moveState,
        ref LocalTransform transform,
        in Pr6MovementData movement,
        ref Pr6StaminaData stamina)
    {
        // считаем горизонтальное расстояние от агента до общей цели в плоскости xz
        float3 toTarget = TargetPosition - transform.Position;
        toTarget.y = 0f;
        float distanceToTarget = math.length(toTarget);

        // условие перехода 1 если агент дошел до радиуса остановки переключаем стейт машину из бега в атаку
        if (distanceToTarget <= movement.StoppingDistance)
        {
            var attackState = AttackStateLookup.GetEnabledRefRW<UnitAttackState>(entity);
            StateMachineUtility.SwitchState(moveState, attackState);
            return;
        }

        // условие перехода 2 если запас выносливости исчерпан переключаем стейт машину из бега в отдых
        if (stamina.Current <= 0.01f)
        {
            var restState = RestStateLookup.GetEnabledRefRW<UnitRestState>(entity);
            StateMachineUtility.SwitchState(moveState, restState);
            return;
        }

        // получаем буфер рассчитанных клеток поля направлений
        DynamicBuffer<FlowFieldCell> cells = GridCellsLookup[GridEntity];
        // определяем в какой клетке сетки сейчас находится агент
        int2 rawCell = FlowFieldGridHelper.WorldToCell(transform.Position, in GridData);
        int2 cellCoord = math.clamp(rawCell, new int2(0, 0), new int2(GridData.Width - 1, GridData.Height - 1));
        FlowFieldCell currentCell = cells[FlowFieldGridHelper.ToFlatIndex(cellCoord, GridData.Width)];

        float3 moveDir = float3.zero;

        // в целевой клетке или совсем рядом с целью направляем агента на свою точку по кругу вокруг цели чтобы агенты не сливались в одну точку
        if (math.all(cellCoord == GridData.LastTargetCell) || distanceToTarget <= GridData.CellSize * 1.4f)
        {
            float ringAngle = entity.Index * 2.399963f;
            float3 personalSpot = TargetPosition + new float3(math.cos(ringAngle), 0f, math.sin(ringAngle)) * (movement.StoppingDistance * 0.92f);
            float3 toSpot = personalSpot - transform.Position;
            toSpot.y = 0f;
            moveDir = math.lengthsq(toSpot) > 0.04f ? math.normalizesafe(toSpot) : math.normalizesafe(toTarget);
        }
        // иначе если для текущей клетки рассчитан вектор flow field ведем агента в центр следующей клетки по этому направлению
        else if (math.lengthsq(currentCell.Direction) > 0.0001f)
        {
            float3 cellCenter = FlowFieldGridHelper.CellToWorldCenter(cellCoord, in GridData, transform.Position.y);
            float3 nextPoint = cellCenter + new float3(currentCell.Direction.x, 0f, currentCell.Direction.y) * GridData.CellSize;
            float3 steer = nextPoint - transform.Position;
            steer.y = 0f;
            moveDir = math.normalizesafe(steer);
        }
        // запасной выход если агент случайно оказался на границе непроходимой клетки ищем ближайшего проходимого соседа с минимальной ценой
        else
        {
            moveDir = FindFallbackDirection(cellCoord, transform.Position, in GridData, in cells);
        }

        // добавляем мягкое отталкивание от ближайших соседей чтобы бегущие персонажи не проходили сквозь друг друга
        float3 separation = ComputeSeparation(transform.Position, in AllUnitTransforms, SeparationRadius);
        float3 combinedDir = math.normalizesafe(moveDir + separation * 0.55f);

        // если клетка относится к болоту скорость движения пропорционально ниже согласно множителю цены поверхности
        float surfaceSpeedFactor = currentCell.CostMultiplier > 1 ? 1f / currentCell.CostMultiplier : 1f;
        // ограничиваем шаг оставшимся расстоянием до радиуса атаки чтобы агент не перепрыгивал цель
        float maxStep = math.max(0f, distanceToTarget - movement.StoppingDistance + 0.02f);
        float stepLength = math.min(movement.Speed * surfaceSpeedFactor * DeltaTime, maxStep);

        // смещаем и плавно поворачиваем агента проверяя что боковое расталкивание не заводит его внутрь стены
        if (math.lengthsq(combinedDir) > 0.0001f)
        {
            float3 candidatePos = transform.Position + combinedDir * stepLength;
            if (!IsWalkableWorldPos(candidatePos, in GridData, in cells))
            {
                candidatePos = transform.Position + moveDir * stepLength;
                combinedDir = moveDir;
            }
            transform.Position = candidatePos;
            transform.Rotation = quaternion.LookRotationSafe(combinedDir, math.up());
        }

        // тратим выносливость за время бега не опуская значение ниже нуля
        stamina.Current = math.max(0f, stamina.Current - stamina.DrainRate * DeltaTime);
    }

    // находит направление к ближайшей соседней достижимой клетке если агент задел край стены
    static float3 FindFallbackDirection(int2 cellCoord, float3 pos, in FlowFieldGridData grid, in DynamicBuffer<FlowFieldCell> cells)
    {
        int bestCost = int.MaxValue;
        float3 bestCenter = pos;

        for (int dz = -1; dz <= 1; dz++)
        {
            for (int dx = -1; dx <= 1; dx++)
            {
                int2 candidate = cellCoord + new int2(dx, dz);
                if (!FlowFieldGridHelper.IsInsideGrid(candidate, in grid)) continue;
                FlowFieldCell c = cells[FlowFieldGridHelper.ToFlatIndex(candidate, grid.Width)];
                if (!c.Walkable || c.BestCost == int.MaxValue) continue;
                if (c.BestCost < bestCost)
                {
                    bestCost = c.BestCost;
                    bestCenter = FlowFieldGridHelper.CellToWorldCenter(candidate, in grid, pos.y);
                }
            }
        }

        float3 delta = bestCenter - pos;
        delta.y = 0f;
        return math.normalizesafe(delta);
    }

    // вычисляет суммарный вектор мягкого расталкивания от ближайших агентов в плоскости xz
    internal static float3 ComputeSeparation(float3 myPos, in NativeArray<LocalTransform> allUnits, float radius)
    {
        float3 push = float3.zero;
        float radiusSq = radius * radius;
        for (int i = 0; i < allUnits.Length; i++)
        {
            float3 diff = myPos - allUnits[i].Position;
            diff.y = 0f;
            float distSq = math.lengthsq(diff);
            if (distSq > 0.0001f && distSq < radiusSq)
            {
                float dist = math.sqrt(distSq);
                push += (diff / dist) * ((radius - dist) / radius);
            }
        }
        return push;
    }

    // проверяет что мировая точка лежит внутри проходимой клетки навигационной сетки
    internal static bool IsWalkableWorldPos(float3 worldPos, in FlowFieldGridData grid, in DynamicBuffer<FlowFieldCell> cells)
    {
        if (cells.Length < grid.Width * grid.Height) return false;
        int2 cell = FlowFieldGridHelper.WorldToCell(worldPos, in grid);
        if (!FlowFieldGridHelper.IsInsideGrid(cell, in grid)) return false;
        return cells[FlowFieldGridHelper.ToFlatIndex(cell, grid.Width)].Walkable;
    }
}

// отдельная система состояния отдыха отрабатывает только для агентов у которых включен тег unitreststate
[BurstCompile]
[UpdateInGroup(typeof(SimulationSystemGroup))]
[UpdateAfter(typeof(UnitMoveStateSystem))]
public partial struct UnitRestStateSystem : ISystem
{
    public void OnCreate(ref SystemState state)
    {
        state.RequireForUpdate<Practice6Config>();
        state.RequireForUpdate<Pr6TargetTag>();
    }

    [BurstCompile]
    public void OnUpdate(ref SystemState state)
    {
        Entity targetEntity = SystemAPI.GetSingletonEntity<Pr6TargetTag>();
        float3 targetPos = SystemAPI.GetComponent<LocalTransform>(targetEntity).Position;

        var job = new UnitRestStateJob
        {
            MoveStateLookup = SystemAPI.GetComponentLookup<UnitMoveToTargetState>(false),
            AttackStateLookup = SystemAPI.GetComponentLookup<UnitAttackState>(false),
            TargetPosition = targetPos,
            DeltaTime = SystemAPI.Time.DeltaTime
        };

        // запускаем обработку отдыхающих агентов параллельно по чанкам
        state.Dependency = job.ScheduleParallel(state.Dependency);
    }
}

// параллельная джоба состояния отдыха держит агента на месте восстанавливает стамину и возвращает его в бег после накопления 50 процентов сил
[BurstCompile]
[WithAll(typeof(Pr6UnitTag))]
public partial struct UnitRestStateJob : IJobEntity
{
    [NativeDisableParallelForRestriction] public ComponentLookup<UnitMoveToTargetState> MoveStateLookup;
    [NativeDisableParallelForRestriction] public ComponentLookup<UnitAttackState> AttackStateLookup;
    public float3 TargetPosition;
    public float DeltaTime;

    void Execute(
        Entity entity,
        EnabledRefRW<UnitRestState> restState,
        in LocalTransform transform,
        in Pr6MovementData movement,
        ref Pr6StaminaData stamina)
    {
        // если цель переставили прямо к отдыхающему агенту он сразу переходит в состояние атаки
        float3 toTarget = TargetPosition - transform.Position;
        toTarget.y = 0f;
        if (math.length(toTarget) <= movement.StoppingDistance)
        {
            var attackState = AttackStateLookup.GetEnabledRefRW<UnitAttackState>(entity);
            StateMachineUtility.SwitchState(restState, attackState);
            return;
        }

        // стоя на месте агент накапливает выносливость но не выше максимального запаса
        stamina.Current = math.min(stamina.Max, stamina.Current + stamina.RecoveryRate * DeltaTime);

        // когда восстановлена хотя бы половина выносливости выключаем отдых и снова включаем состояние движения к цели
        if (stamina.Current >= stamina.Max * 0.5f)
        {
            var moveState = MoveStateLookup.GetEnabledRefRW<UnitMoveToTargetState>(entity);
            StateMachineUtility.SwitchState(restState, moveState);
        }
    }
}

// отдельная система состояния атаки обрабатывает только тех агентов у которых включен тег unitattackstate
[BurstCompile]
[UpdateInGroup(typeof(SimulationSystemGroup))]
[UpdateAfter(typeof(UnitRestStateSystem))]
public partial struct UnitAttackStateSystem : ISystem
{
    EntityQuery m_allUnitsQuery;

    public void OnCreate(ref SystemState state)
    {
        state.RequireForUpdate<Practice6Config>();
        state.RequireForUpdate<FlowFieldGridData>();
        state.RequireForUpdate<Pr6TargetTag>();

        m_allUnitsQuery = state.GetEntityQuery(
            ComponentType.ReadOnly<Pr6UnitTag>(),
            ComponentType.ReadOnly<LocalTransform>());
    }

    [BurstCompile]
    public void OnUpdate(ref SystemState state)
    {
        Entity gridEntity = SystemAPI.GetSingletonEntity<FlowFieldGridData>();
        FlowFieldGridData gridData = SystemAPI.GetComponent<FlowFieldGridData>(gridEntity);

        Entity targetEntity = SystemAPI.GetSingletonEntity<Pr6TargetTag>();
        float3 targetPos = SystemAPI.GetComponent<LocalTransform>(targetEntity).Position;

        // читаем снимок позиций агентов чтобы стоящие у цели персонажи мягко рассредоточились вокруг куба
        NativeArray<LocalTransform> allUnitTransforms = m_allUnitsQuery.ToComponentDataArray<LocalTransform>(state.WorldUpdateAllocator);

        var job = new UnitAttackStateJob
        {
            MoveStateLookup = SystemAPI.GetComponentLookup<UnitMoveToTargetState>(false),
            GridCellsLookup = SystemAPI.GetBufferLookup<FlowFieldCell>(true),
            AllUnitTransforms = allUnitTransforms,
            GridEntity = gridEntity,
            GridData = gridData,
            TargetPosition = targetPos,
            SeparationRadius = 1.15f,
            DeltaTime = SystemAPI.Time.DeltaTime
        };

        // запускаем состояние атаки параллельно без записи в общий синглтон чтобы исключить гонки потоков
        state.Dependency = job.ScheduleParallel(state.Dependency);
    }
}

// параллельная джоба состояния атаки поворачивает агента к цели разводит соседей вокруг куба и возвращает в бег если цель переместили
[BurstCompile]
[WithAll(typeof(Pr6UnitTag))]
public partial struct UnitAttackStateJob : IJobEntity
{
    [NativeDisableParallelForRestriction] public ComponentLookup<UnitMoveToTargetState> MoveStateLookup;
    [ReadOnly] public BufferLookup<FlowFieldCell> GridCellsLookup;
    [ReadOnly] public NativeArray<LocalTransform> AllUnitTransforms;
    public Entity GridEntity;
    public FlowFieldGridData GridData;
    public float3 TargetPosition;
    public float SeparationRadius;
    public float DeltaTime;

    void Execute(
        Entity entity,
        EnabledRefRW<UnitAttackState> attackState,
        ref LocalTransform transform,
        in Pr6MovementData movement,
        ref Pr6StaminaData stamina,
        ref Pr6AttackData attack)
    {
        float3 toTarget = TargetPosition - transform.Position;
        toTarget.y = 0f;
        float distance = math.length(toTarget);

        // если цель сдвинули дальше радиуса остановки с небольшим запасом переключаем стейт машину обратно в движение по новому flow field
        if (distance > movement.StoppingDistance * 1.15f)
        {
            attack.Timer = 0f;
            var moveState = MoveStateLookup.GetEnabledRefRW<UnitMoveToTargetState>(entity);
            StateMachineUtility.SwitchState(attackState, moveState);
            return;
        }

        // мягко раздвигаем агентов стоящих слишком близко друг к другу у куба цели не выходя за радиус атаки и стены
        float3 separation = UnitMoveStateJob.ComputeSeparation(transform.Position, in AllUnitTransforms, SeparationRadius);
        if (math.lengthsq(separation) > 0.0001f)
        {
            float3 candidate = transform.Position + math.normalizesafe(separation) * (1.8f * DeltaTime);
            float3 fromTarget = candidate - TargetPosition;
            fromTarget.y = 0f;
            float candDist = math.length(fromTarget);
            float minRing = math.min(0.95f, movement.StoppingDistance * 0.75f);
            float maxRing = movement.StoppingDistance * 1.02f;
            if (candDist > 0.001f && (candDist < minRing || candDist > maxRing))
            {
                float clamped = math.clamp(candDist, minRing, maxRing);
                candidate.x = TargetPosition.x + (fromTarget.x / candDist) * clamped;
                candidate.z = TargetPosition.z + (fromTarget.z / candDist) * clamped;
            }
            DynamicBuffer<FlowFieldCell> cells = GridCellsLookup[GridEntity];
            if (UnitMoveStateJob.IsWalkableWorldPos(candidate, in GridData, in cells))
            {
                transform.Position = candidate;
                toTarget = TargetPosition - transform.Position;
                toTarget.y = 0f;
                distance = math.length(toTarget);
            }
        }

        // разворачиваем стоящего у базы агента лицом к цели
        if (distance > 0.001f)
        {
            transform.Rotation = quaternion.LookRotationSafe(toTarget / distance, math.up());
        }

        // возле базы агент также постепенно восстанавливает силы чтобы быть готовым к погоне при смене позиции цели
        stamina.Current = math.min(stamina.Max, stamina.Current + stamina.RecoveryRate * 0.5f * DeltaTime);

        // накапливаем таймер удара и фиксируем атаку в собственном компоненте этого агента без конфликта между потоками
        attack.Timer += DeltaTime;
        if (attack.Timer >= attack.AttackInterval)
        {
            attack.Timer -= attack.AttackInterval;
            attack.HitsDone++;
        }
    }
}
