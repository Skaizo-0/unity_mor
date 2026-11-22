// подключаем атрибут burstcompile для компиляции поддерживаемого кода в оптимизированный машинный код
using Unity.Burst;
// подключаем readonly для безопасного чтения нативных данных в джобе
using Unity.Collections;
// подключаем isystem systemstate systemapi и ijobentity из ecs
using Unity.Entities;
// подключаем float3 и математические функции math
using Unity.Mathematics;
// подключаем collisionworld physicsvelocity raycastinput и фильтры unity physics
using Unity.Physics;
// подключаем группы систем физического цикла
using Unity.Physics.Systems;
// подключаем localtransform для чтения позиции юнита и цели
using Unity.Transforms;

// атрибут burstcompile разрешает burst компиляцию системы но сам по себе не запускает многопоточность
[BurstCompile]
// updateingroup помещает систему внутрь physicssystemgroup typeof передает тип группы а не ее экземпляр
[UpdateInGroup(typeof(PhysicsSystemGroup))]
// задаем порядок до подготовки текущего физического мира чтобы изменения ecs скорости попали в этот шаг физики луч читает доступный collisionworld предыдущей подготовки
// теперь эта система не читает collisionworld а использует только сохраненный результат groundprobesystem
[UpdateBefore(typeof(PhysicsInitializeGroup))]
// partial позволяет генератору ecs дополнить структуру isystem обозначает систему с методами жизненного цикла
public partial struct PhysicsUnitMovementSystem : ISystem
// открываем блок предыдущего объявления или условия
{
    // oncreate вызывается при создании системы ref передает состояние системы по ссылке
    public void OnCreate(ref SystemState state)
    // открываем блок предыдущего объявления или условия
    {
        // requireforupdate запрещает обновление пока нет метки конфигурации практики 4
        state.RequireForUpdate<Practice4Config>();
        // система также ждет physicsworldsingleton без него нельзя получить collisionworld
        state.RequireForUpdate<PhysicsWorldSingleton>();
    // закрываем текущий блок фигурные скобки задают границы области кода
    }

    // разрешаем burst компиляцию метода обновления
    [BurstCompile]
    // onupdate выполняется при обновлении физической группы время здесь относится к фиксированному шагу а не к частоте ongui
    public void OnUpdate(ref SystemState state)
    // открываем блок предыдущего объявления или условия
    {
        // trygetsingletonentity ищет единственную цель out var сохраняет найденный entity в target знак восклицания отрицает успех при неуспехе return завершает обновление
        if (!SystemAPI.TryGetSingletonEntity<TargetTag>(out var target)) return;
        // создаем значение джобы new не запускает вычисления а только подготавливает данные
        var job = new PhysicsUnitMovementJob
        // открываем блок предыдущего объявления или условия
        {
            // получаем singleton физического мира и передаем collisionworld в поле world джобы это снимок доступных физических тел
            // World = SystemAPI.GetSingleton<PhysicsWorldSingleton>().CollisionWorld,
            // получаем localtransform цели и копируем position в поле target допустимо для наших корневых объектов без родителей
            Target = SystemAPI.GetComponent<LocalTransform>(target).Position,
            // копируем длительность текущего фиксированного шага для одинаковой скорости независимо от частоты кадров
            DeltaTime = SystemAPI.Time.DeltaTime
        // закрываем инициализатор точка с запятой завершает объявление
        };
        // scheduleparallel планирует обработку сущностей по рабочим потокам входной jobhandle задает зависимости возвращенный handle сохраняем чтобы зависимые задачи дождались результата
        state.Dependency = job.ScheduleParallel(state.Dependency);
    // закрываем текущий блок фигурные скобки задают границы области кода
    }
// закрываем текущий блок фигурные скобки задают границы области кода
}

// burst оптимизирует код джобы многопоточность выбирается вызовом scheduleparallel
[BurstCompile]
// withall добавляет фильтр по physicsunittag в автоматически созданный запрос
[WithAll(typeof(PhysicsUnitTag))]
// ijobentity генерирует перебор entity с компонентами из execute один вызов execute обрабатывает одного подходящего юнита
public partial struct PhysicsUnitMovementJob : IJobEntity
// открываем блок предыдущего объявления или условия
{
    // readonly запрещает запись через world и объявляет планировщику что collisionworld только читается параллельно
    // [ReadOnly] public CollisionWorld World;
    // переданная позиция цели одинакова для всех юнитов в этом запуске джобы
    public float3 Target;
    // float deltatime хранит длительность шага в секундах
    public float DeltaTime;

    // execute вызывается для каждого юнита in дает ссылку только для чтения transform и move ref дает чтение и изменение physicsvelocity
    void Execute(in LocalTransform transform, in MoveToTargetData move, ref PhysicsVelocity velocity,
        // продолжение списка параметров ref позволяет менять настоящий компонент стамины и результаты проверки данного entity
        ref StaminaData stamina, ref GroundProbeData probe)
    // открываем блок предыдущего объявления или условия
    {
        // вычитание векторов дает направление и расстояние от позиции юнита до цели
        float3 delta = Target - transform.Position;
        // присваиваем вертикальной составляющей ноль чтобы считать движение только по плоскости xz
        delta.y = 0f;
        // length возвращает длину вектора delta то есть горизонтальное расстояние до цели
        float distance = math.length(delta);
        // normalizesafe делает единичное направление и безопасно возвращает нулевой вектор если длина исходного вектора равна нулю
        float3 dir = math.normalizesafe(delta);
        /*
        // луч проверяет пол немного впереди и не видит собственный коллайдер
        // переносим точку проверки на 0.65 вперед по направлению к цели чтобы заметить край до попадания центра шарика в разрыв
        float3 sample = transform.Position + dir * 0.65f;
        // создаем структуру параметров луча начало конец и фильтр
        var input = new RaycastInput
        // открываем блок предыдущего объявления или условия
        {
            // начало луча на 0.25 выше точки проверки координаты задаются в доступном collisionworld
            Start = sample + new float3(0f, 0.25f, 0f),
            // конец луча на 1.25 ниже точки проверки поэтому луч направлен вниз и имеет длину 1.5
            End = sample - new float3(0f, 1.25f, 0f),
            // belongsto задает бит запроса collideswith разрешает попадания только в пол groupindex ноль оставляет стандартную двустороннюю проверку масок
            Filter = new CollisionFilter { BelongsTo = Pr4_Layers.Probe, CollidesWith = Pr4_Layers.Ground, GroupIndex = 0 }
        // закрываем инициализатор точка с запятой завершает объявление
        };
        // castray выполняет запрос внутри параллельной ijobentity bool результат сохраняем в hasground out возвращает сведения о ближайшем попадании
        probe.HasGround = World.CastRay(input, out Unity.Physics.RaycastHit hit);
        // сохраняем позицию попадания для диагностики при hasground false эта позиция не означает найденный пол
        probe.HitPosition = hit.Position;
        // оператор плюс плюс увеличивает счетчик выполненных лучей на один
        probe.CastCount++;
        */
        // результат луча подготовлен отдельной джобой после построения актуального мира
        // сравнение меньше или равно возвращает bool и определяет достигнут ли радиус остановки у цели
        probe.AtTarget = distance <= move.StoppingDistance;
        // сначала полностью обнуляем линейную скорость чтобы при любом раннем return юнит не продолжал ехать по старой скорости
        velocity.Linear = float3.zero;
        // обнуляем угловую скорость чтобы физика не вращала шарик
        velocity.Angular = float3.zero;
        // если остаток стамины не больше 0.01 включаем запоминаемый флаг истощения порог немного выше строгого нуля
        if (stamina.Current <= 0.01f) stamina.IsExhausted = true;
        // двойная вертикальная черта это логическое или останавливаемся у цели либо без пола либо при истощении восклицание отрицает hasground
        if (probe.AtTarget || !probe.HasGround || stamina.IsExhausted)
        // открываем блок предыдущего объявления или условия
        {
            // восстанавливаем recoveryrate умноженное на время math min не разрешает превысить максимум
            stamina.Current = math.min(stamina.Max, stamina.Current + stamina.RecoveryRate * DeltaTime);
            // после накопления половины максимума снимаем истощение множитель 0.5f означает пятьдесят процентов
            if (stamina.Current >= stamina.Max * 0.5f) stamina.IsExhausted = false;
            // выходим только из execute этого entity следующий шаг движения возможен в следующем вызове а не в этой ветке
            return;
        // закрываем текущий блок фигурные скобки задают границы области кода
        }
        // ограничиваем скорость оставшимся путем до радиуса остановки max защищает от отрицательного пути и деления на ноль min не разрешает превысить заданную скорость
        float speed = math.min(move.Speed, math.max(0f, distance - move.StoppingDistance) / math.max(DeltaTime, 0.00001f));
        // задаем линейную скорость как единичное направление умноженное на скорость позицию затем изменяет физический движок
        velocity.Linear = dir * speed;
        // расходуем стамину за время движения math max ограничивает минимум нулем
        stamina.Current = math.max(0f, stamina.Current - stamina.DrainRate * DeltaTime);
    // закрываем текущий блок фигурные скобки задают границы области кода
    }
// закрываем текущий блок фигурные скобки задают границы области кода
}
