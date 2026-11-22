using Unity.Burst;
using Unity.Entities;

// интерфейс передает только намерение а обработка всех юнитов остается в ecs
// burstcompile разрешает оптимизацию поддерживаемого кода но параллельность задается отдельным scheduleparallel
[BurstCompile]
// система находится в обычной группе симуляции typeof передает тип группы в атрибут
[UpdateInGroup(typeof(SimulationSystemGroup))]
// восстановление планируется после фиксированных физических шагов чтобы не менять состояние посреди подготовки физики
[UpdateAfter(typeof(FixedStepSimulationSystemGroup))]
// partial позволяет генератору ecs дописать код struct реализует интерфейс системы isystem
public partial struct RestoreStaminaSystem : ISystem
{
    // выражение после стрелки это короткая запись тела метода requireforupdate отключает систему пока компонент команд не загружен
    public void OnCreate(ref SystemState state) => state.RequireForUpdate<Practice5Commands>();

    // метод планирования можно компилировать burst он не обращается к управляемому интерфейсу
    [BurstCompile]
    // onupdate получает systemstate по ссылке чтобы сохранять зависимости джобов
    public void OnUpdate(ref SystemState state)
    {
        // getsingletonrw получает ссылку на единственный компонент команд rw разрешает изменение а не только чтение
        var commands = SystemAPI.GetSingletonRW<Practice5Commands>();
        // valuero читает флаг восклицание отрицает его если команды нет выходим без запуска массовой работы
        if (!commands.ValueRO.RestoreStamina) return;
        // сбрасываем запрос до планирования чтобы не восстанавливать стамину каждый следующий кадр
        commands.ValueRW.RestoreStamina = false;
        // плюс плюс увеличивает счетчик принятых запросов это еще не подтверждение завершения джобы
        commands.ValueRW.RestoreExecutions++;
        // создаем джобу и планируем параллельный перебор с входным jobhandle новый handle сохраняем в dependency чтобы зависимые обращения дождались результата
        state.Dependency = new RestoreStaminaJob().ScheduleParallel(state.Dependency);
    }
}

// burst оптимизирует числовую обработку компонентов
[BurstCompile]
// withall добавляет метку physicsunittag в запрос поэтому обычные нефизические entity не обрабатываются
[WithAll(typeof(PhysicsUnitTag))]
// ijobentity автоматически строит перебор подходящих сущностей по параметрам execute
public partial struct RestoreStaminaJob : IJobEntity
{
    // ref stamina дает доступ к изменению компонента in health разрешает только чтение здоровья
    void Execute(ref StaminaData stamina, in HealthData health)
    {
        // мертвым юнитам не восстанавливаем силы return завершает обработку только этого entity
        if (health.Current <= 0f) return;
        // восстановление по кнопке мгновенное текущее значение становится равным максимуму
        stamina.Current = stamina.Max;
        // снимаем запоминаемый флаг истощения иначе юнит мог бы продолжить отдыхать даже с полной стаминой
        stamina.IsExhausted = false;
    }
}
