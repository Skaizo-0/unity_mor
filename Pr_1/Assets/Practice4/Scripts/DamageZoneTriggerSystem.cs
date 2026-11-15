// подключаем burst компилятор для поддерживаемых методов системы и джобы
using Unity.Burst;
// подключаем атрибут readonly для таблиц компонентов только на чтение
using Unity.Collections;
// подключаем ecs systemapi entity и componentlookup
using Unity.Entities;
// подключаем math max для ограничения здоровья снизу
using Unity.Mathematics;
// подключаем simulation singleton trigger event и интерфейс событийной джобы
using Unity.Physics;
// подключаем группы физической симуляции и экспорт результатов
using Unity.Physics.Systems;

// разрешаем burst компиляцию системы это не делает событийную джобу параллельной
[BurstCompile]
// система обновляется внутри группы физики а не независимо в обычном update
[UpdateInGroup(typeof(PhysicsSystemGroup))]
// обрабатываем события после physicssimulationgroup когда текущий шаг уже сформировал события пересечения
[UpdateAfter(typeof(PhysicsSimulationGroup))]
// ставим обработку перед экспортом результатов физики запись здоровья не меняет геометрию или скорость тел
[UpdateBefore(typeof(ExportPhysicsWorld))]
// partial нужен генератору ecs struct реализует интерфейс isystem
public partial struct DamageZoneTriggerSystem : ISystem
// открываем блок предыдущего объявления или условия
{
    // oncreate один раз задает условия запуска системы
    public void OnCreate(ref SystemState state)
    // открываем блок предыдущего объявления или условия
    {
        // не обновляем систему без конфигурации практики 4
        state.RequireForUpdate<Practice4Config>();
        // не обновляем систему без singleton симуляции из которого джоба получит поток событий
        state.RequireForUpdate<SimulationSingleton>();
    // закрываем текущий блок фигурные скобки задают границы области кода
    }

    // разрешаем burst оптимизацию метода планирования
    [BurstCompile]
    // onupdate подготавливает таблицы компонентов и ставит обработку событий в очередь
    public void OnUpdate(ref SystemState state)
    // открываем блок предыдущего объявления или условия
    {
        // создаем экземпляр джобы и заполняем ее поля
        var job = new DamageZoneTriggerJob
        // открываем блок предыдущего объявления или условия
        {
            // componentlookup позволяет найти компонент по произвольному entity true задает доступ только на чтение для настроек зоны
            Zones = SystemAPI.GetComponentLookup<DamageZoneData>(true),
            // получаем таблицу меток юнитов только для чтения чтобы отличать юнитов от других тел
            Units = SystemAPI.GetComponentLookup<PhysicsUnitTag>(true),
            // false разрешает чтение и запись здоровья по entity в последовательной событийной джобе
            Health = SystemAPI.GetComponentLookup<HealthData>(false),
            // получаем доступ на запись результатов проверки чтобы увеличить счетчик событий
            Probes = SystemAPI.GetComponentLookup<GroundProbeData>(false),
            // передаем длительность фиксированного шага для урона в единицах за секунду
            DeltaTime = SystemAPI.Time.DeltaTime
        // закрываем инициализатор точка с запятой завершает объявление
        };
        // schedule с simulationsingleton планирует последовательную обработку физического потока событий зависимость сохраняем в state dependency это не scheduleparallel
        state.Dependency = job.Schedule(SystemAPI.GetSingleton<SimulationSingleton>(), state.Dependency);
    // закрываем текущий блок фигурные скобки задают границы области кода
    }
// закрываем текущий блок фигурные скобки задают границы области кода
}

// burst оптимизирует код обработки событий
[BurstCompile]
// itriggereventsjob вызывает execute для каждого события триггера этого шага джоба последовательная поэтому записи здоровья внутри нее не конкурируют друг с другом
public struct DamageZoneTriggerJob : ITriggerEventsJob
// открываем блок предыдущего объявления или условия
{
    // readonly таблица зон доступна только для чтения по ключу entity
    [ReadOnly] public ComponentLookup<DamageZoneData> Zones;
    // readonly таблица меток нужна для проверки что второй участник действительно юнит
    [ReadOnly] public ComponentLookup<PhysicsUnitTag> Units;
    // таблица здоровья разрешает чтение и запись так как событийная джоба последовательно применяет урон
    public ComponentLookup<HealthData> Health;
    // таблица результатов луча используется также для счетчика событий зоны
    public ComponentLookup<GroundProbeData> Probes;
    // длительность шага симуляции хранится отдельно потому что execute получает только событие
    public float DeltaTime;

    // метод execute получает triggerevent с двумя сущностями методичка не гарантирует какая из них окажется зоной
    public void Execute(TriggerEvent e)
    // открываем блок предыдущего объявления или условия
    {
        // проверяем вариант где a зона а b юнит apply отсеет неподходящую пару
        Apply(e.EntityA, e.EntityB);
        // проверяем обратный вариант где b зона а a юнит как рекомендует методичка
        Apply(e.EntityB, e.EntityA);
    // закрываем текущий блок фигурные скобки задают границы области кода
    }

    // вспомогательный метод apply принимает два идентификатора предполагаемую зону и предполагаемого юнита
    void Apply(Entity zone, Entity unit)
    // открываем блок предыдущего объявления или условия
    {
        // если нет хотя бы одного нужного компонента выходим вертикальные черты означают логическое или восклицания отрицают результат hascomponent
        if (!Zones.HasComponent(zone) || !Units.HasComponent(unit) || !Health.HasComponent(unit)) return;
        // квадратные скобки componentlookup читают копию компонента здоровья для указанного entity
        var health = Health[unit];
        // отнимаем урон зоны за один шаг и ограничиваем результат нулем события приходят каждый шаг пересечения а не только при входе
        health.Current = math.max(0f, health.Current - Zones[zone].DamagePerSecond * DeltaTime);
        // записываем измененную копию обратно в компонент без этой строки изменение локальной переменной health не сохранилось бы
        Health[unit] = health;
        // проверяем наличие необязательного компонента диагностики перед обращением к нему
        if (Probes.HasComponent(unit))
        // открываем блок предыдущего объявления или условия
        {
            // читаем копию groundprobedata для данного юнита
            var probe = Probes[unit];
            // увеличиваем число шагов с событием зоны на один это не аналог ontriggerenter
            probe.TriggerSteps++;
            // записываем измененную копию диагностики обратно на entity
            Probes[unit] = probe;
        // закрываем текущий блок фигурные скобки задают границы области кода
        }
    // закрываем текущий блок фигурные скобки задают границы области кода
    }
// закрываем текущий блок фигурные скобки задают границы области кода
}
