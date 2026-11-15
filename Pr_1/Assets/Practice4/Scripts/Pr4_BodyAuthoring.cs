// подключаем baker entity icomponentdata и ссылки на blob из ecs
using Unity.Entities;
// подключаем float3 quaternion и math для данных физики
using Unity.Mathematics;
// подключаем компоненты и геометрию unity physics это не обычный unityengine physics
using Unity.Physics;
// подключаем monobehaviour и vector3 для настроек в инспекторе
using UnityEngine;

// запекаем физические тела с явными фильтрами слоев
// public class объявляет класс monobehaviour позволяет добавить этот authoring на gameobject исходного объекта сцены
public class Pr4_BodyAuthoring : MonoBehaviour
// открываем блок предыдущего объявления или условия
{
    // enum задает три именованных варианта тела unit это шарик ground это пол damagezone это опасная зона
    public enum BodyKind { Unit, Ground, DamageZone }
    // публичное поле перечисления появляется в инспекторе и выбирает ветку запекания
    public BodyKind kind;
    // vector3 one означает размер 1 по каждой оси это размер коробки коллайдера а не автоматическое изменение дочернего меша
    public Vector3 size = Vector3.one;
    // float хранит дробное число суффикс f задает тип float здесь стартовое значение урона за секунду
    public float damagePerSecond = 30f;

    // вложенный класс наследует baker с параметром типа pr4_bodyauthoring unity передаст ему настройки этого компонента
    class BodyBaker : Baker<Pr4_BodyAuthoring>
    // открываем блок предыдущего объявления или условия
    {
        // override переопределяет метод bake родителя void означает отсутствие возвращаемого результата a это исходный authoring
        public override void Bake(Pr4_BodyAuthoring a)
        // открываем блок предыдущего объявления или условия
        {
            // оператор двойное равно сравнивает выбранный вариант с unit результат записываем в bool
            bool unit = a.kind == BodyKind.Unit;
            // getentity получает сущность текущего объекта оператор вопросительный знак и двоеточие выбирает dynamic для юнита и renderable для неподвижных объектов
            Entity entity = GetEntity(unit ? TransformUsageFlags.Dynamic : TransformUsageFlags.Renderable);
            // var выводит тип автоматически new создает значение collisionfilter далее инициализируем его поля
            var filter = new CollisionFilter
            // открываем блок предыдущего объявления или условия
            {
                // belongsto это маска принадлежности коллайдера вложенный тернарный оператор выбирает бит юнита пола или зоны
                BelongsTo = unit ? Pr4_Layers.Unit : a.kind == BodyKind.Ground ? Pr4_Layers.Ground : Pr4_Layers.Zone,
                // collideswith задает разрешенные маски оператор вертикальная черта объединяет биты юнит видит пол и зону пол видит юнита и луч зона видит юнита
                CollidesWith = unit ? Pr4_Layers.Ground | Pr4_Layers.Zone : a.kind == BodyKind.Ground ? Pr4_Layers.Unit | Pr4_Layers.Probe : Pr4_Layers.Unit,
                // groupindex равен нулю поэтому действуют маски положительный одинаковый индекс принудительно разрешает пару отрицательный запрещает
                GroupIndex = 0
            // закрываем инициализатор точка с запятой завершает объявление
            };
            // берем исходные параметры физического материала явно указываем unity physics чтобы не спутать с материалом рендера
            var material = Unity.Physics.Material.Default;
            // обнуляем коэффициент трения чтобы контакт с полом не тормозил заданное горизонтальное движение
            material.Friction = 0f;
            // для зоны включаем raisetriggerevents то есть события без твердого препятствия для остальных тел оставляем обычное столкновение
            material.CollisionResponse = a.kind == BodyKind.DamageZone ? CollisionResponsePolicy.RaiseTriggerEvents : CollisionResponsePolicy.Collide;
            // объявляем ссылку на blob с коллайдером геометрия хранится в неуправляемой памяти это не компонент unityengine collider
            BlobAssetReference<Unity.Physics.Collider> collider;
            // if выбирает сферическую геометрию только для тела юнита следующая строка выполняется при unit равном true
            if (unit)
                // создаем сферический коллайдер радиуса 0.5 с центром в нуле и передаем ему filter и физический material фигурные скобки задают поля геометрии
                collider = Unity.Physics.SphereCollider.Create(new SphereGeometry { Center = float3.zero, Radius = 0.5f }, filter, material);
            // else выбирает коробку для пола и опасной зоны когда условие unit ложно
            else
                // создаем boxcollider преобразуем vector3 size в float3 quaternion identity означает отсутствие поворота bevelradius ноль означает отсутствие скругления
                collider = Unity.Physics.BoxCollider.Create(new BoxGeometry { Center = float3.zero, Size = (float3)a.size, Orientation = quaternion.identity, BevelRadius = 0f }, filter, material);
            // регистрируем collider через addblobasset ref позволяет методу заменить ссылку при дедупликации out подчеркивание отбрасывает ненужный хеш памятью управляет baking
            AddBlobAsset(ref collider, out _);
            // добавляем компонент physicscollider который хранит ссылку на созданную геометрию
            AddComponent(entity, new PhysicsCollider { Value = collider });
            // addsharedcomponent добавляет разделяемый компонент physicsworldindex ноль относит тело к основному физическому миру
            AddSharedComponent(entity, new PhysicsWorldIndex { Value = 0 });
            // дополнительные компоненты движения добавляем только юниту статический пол и зона не получают physicsvelocity
            if (unit)
            // открываем блок предыдущего объявления или условия
            {
                // добавляем метку физического юнита по ней работают новые системы а старая система исключает такие сущности
                AddComponent<PhysicsUnitTag>(entity);
                // добавляем компонент результатов луча все поля структуры сначала имеют нулевые значения
                AddComponent<GroundProbeData>(entity);
                // добавляем physicsvelocity с нулевыми linear и angular этот компонент задает линейную и угловую скорость
                AddComponent(entity, new PhysicsVelocity());
                // createdynamic строит данные массы из свойств коллайдера и массы 1 единица это динамическое тело
                var mass = PhysicsMass.CreateDynamic(collider.Value.MassProperties, 1f);
                // обнуляем обратные моменты инерции по всем осям чтобы физика не раскручивала шарик это явный аналог ограничения вращения из методички
                mass.InverseInertia = float3.zero;
                // прикрепляем настроенную структуру physicsmass к entity
                AddComponent(entity, mass);
                // gravityfactor ноль отключает действие гравитации на этот юнит его высота остается постоянной
                AddComponent(entity, new PhysicsGravityFactor { Value = 0f });
                // physicsdamping задает затухание скоростей нулевые значения не добавляют линейного или углового торможения
                AddComponent(entity, new PhysicsDamping { Linear = 0f, Angular = 0f });
            // закрываем текущий блок фигурные скобки задают границы области кода
            }
            // отдельная ветка выполняется только для объекта опасной зоны
            if (a.kind == BodyKind.DamageZone)
            // открываем блок предыдущего объявления или условия
            {
                // создаем компонент урона math max выбирает большее из нуля и настройки чтобы отрицательный урон не лечил юнитов
                AddComponent(entity, new DamageZoneData { DamagePerSecond = math.max(0f, a.damagePerSecond) });
                // добавляем метку наличия конфигурации практики на сцене должна быть ровно одна такая конфигурационная зона
                AddComponent<Practice4Config>(entity);
                // добавляем physicsstep default это конфигурация симуляции из методички она должна быть единственной в физическом мире
                AddComponent(entity, PhysicsStep.Default);
            // закрываем текущий блок фигурные скобки задают границы области кода
            }
        // закрываем текущий блок фигурные скобки задают границы области кода
        }
    // закрываем текущий блок фигурные скобки задают границы области кода
    }
// закрываем текущий блок фигурные скобки задают границы области кода
}
