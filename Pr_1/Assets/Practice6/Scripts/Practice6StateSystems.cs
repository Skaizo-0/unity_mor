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
    public void OnCreate(ref SystemState state)
    {
        // запускаем систему только в сцене шестой практики при наличии сетки и общей цели
        state.RequireForUpdate<Practice6Config>();
        state.RequireForUpdate<FlowFieldGridData>();
        state.RequireForUpdate<Pr6TargetTag>();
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

        // подготавливаем burst джобу состояния бега и передаем таблицы остальных состояний для переключения
        var job = new UnitMoveStateJob
        {
            RestStateLookup = SystemAPI.GetComponentLookup<UnitRestState>(false),
            AttackStateLookup = SystemAPI.GetComponentLookup<UnitAttackState>(false),
            GridCellsLookup = SystemAPI.GetBufferLookup<FlowFieldCell>(true),
            GridEntity = gridEntity,
            GridData = gridData,
            TargetPosition = targetPos,
            DeltaTime = SystemAPI.Time.DeltaTime
        };

        // планируем выполнение на рабочем потоке последовательно чтобы безопасно менять битовые маски состояний в чанке
        state.Dependency = job.Schedule(state.Dependency);
    }
}

// джоба состояния движения идет по векторам flow field расходует выносливость и проверяет условия перехода в отдых или атаку
[BurstCompile]
[WithAll(typeof(Pr6UnitTag))]
public partial struct UnitMoveStateJob : IJobEntity
{
    // атрибут разрешает запись в таблицы соседних тегов состояний для вызова getenabledrefrw как в примере из шпаргалки
    [NativeDisableParallelForRestriction] public ComponentLookup<UnitRestState> RestStateLookup;
    [NativeDisableParallelForRestriction] public ComponentLookup<UnitAttackState> AttackStateLookup;
    // буфер клеток поля направлений передается только для чтения
    [ReadOnly] public BufferLookup<FlowFieldCell> GridCellsLookup;
    public Entity GridEntity;
    public FlowFieldGridData GridData;
    public float3 TargetPosition;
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

        // в целевой клетке или совсем рядом с целью направляем агента прямо на координаты цели
        if (math.all(cellCoord == GridData.LastTargetCell) || distanceToTarget <= GridData.CellSize * 1.25f)
        {
            moveDir = math.normalizesafe(toTarget);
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

        // если клетка относится к болоту скорость движения пропорционально ниже согласно множителю цены поверхности
        float surfaceSpeedFactor = currentCell.CostMultiplier > 1 ? 1f / currentCell.CostMultiplier : 1f;
        // ограничиваем шаг оставшимся расстоянием до радиуса атаки чтобы агент не перепрыгивал цель
        float maxStep = math.max(0f, distanceToTarget - movement.StoppingDistance + 0.02f);
        float stepLength = math.min(movement.Speed * surfaceSpeedFactor * DeltaTime, maxStep);

        // смещаем и плавно поворачиваем агента вдоль выбранного направления маршрута
        if (math.lengthsq(moveDir) > 0.0001f)
        {
            transform.Position += moveDir * stepLength;
            transform.Rotation = quaternion.LookRotationSafe(moveDir, math.up());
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

        state.Dependency = job.Schedule(state.Dependency);
    }
}

// джоба состояния отдыха держит агента на месте восстанавливает стамину и возвращает его в бег после накопления 50 процентов сил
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
    public void OnCreate(ref SystemState state)
    {
        state.RequireForUpdate<Practice6Config>();
        state.RequireForUpdate<Pr6TargetTag>();
        state.RequireForUpdate<Practice6Commands>();
    }

    [BurstCompile]
    public void OnUpdate(ref SystemState state)
    {
        Entity targetEntity = SystemAPI.GetSingletonEntity<Pr6TargetTag>();
        float3 targetPos = SystemAPI.GetComponent<LocalTransform>(targetEntity).Position;
        Entity commandEntity = SystemAPI.GetSingletonEntity<Practice6Commands>();

        var job = new UnitAttackStateJob
        {
            MoveStateLookup = SystemAPI.GetComponentLookup<UnitMoveToTargetState>(false),
            CommandsLookup = SystemAPI.GetComponentLookup<Practice6Commands>(false),
            CommandEntity = commandEntity,
            TargetPosition = targetPos,
            DeltaTime = SystemAPI.Time.DeltaTime
        };

        state.Dependency = job.Schedule(state.Dependency);
    }
}

// джоба состояния атаки поворачивает агента к цели считает удары и возвращает агента в поиск пути если цель переместили
[BurstCompile]
[WithAll(typeof(Pr6UnitTag))]
public partial struct UnitAttackStateJob : IJobEntity
{
    [NativeDisableParallelForRestriction] public ComponentLookup<UnitMoveToTargetState> MoveStateLookup;
    [NativeDisableParallelForRestriction] public ComponentLookup<Practice6Commands> CommandsLookup;
    public Entity CommandEntity;
    public float3 TargetPosition;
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

        // разворачиваем стоящего у базы агента лицом к цели
        if (distance > 0.001f)
        {
            transform.Rotation = quaternion.LookRotationSafe(toTarget / distance, math.up());
        }

        // возле базы агент также постепенно восстанавливает силы чтобы быть готовым к погоне при смене позиции цели
        stamina.Current = math.min(stamina.Max, stamina.Current + stamina.RecoveryRate * 0.5f * DeltaTime);

        // накапливаем таймер удара и фиксируем атаку по истечении интервала
        attack.Timer += DeltaTime;
        if (attack.Timer >= attack.AttackInterval)
        {
            attack.Timer -= attack.AttackInterval;
            attack.HitsDone++;

            // увеличиваем общий счетчик попаданий по цели для отображения в диагностике интерфейса
            Practice6Commands cmds = CommandsLookup[CommandEntity];
            cmds.TotalAttackHits++;
            CommandsLookup[CommandEntity] = cmds;
        }
    }
}
