// using открывает пространство имен unity entities чтобы писать icomponentdata без полного имени
using Unity.Entities;
// подключаем float3 для хранения трех координат одним значением
using Unity.Mathematics;

// public делает тип доступным другим скриптам struct объявляет структуру а icomponentdata делает ее компонентом ecs пустые скобки означают метку без полей
public struct PhysicsUnitTag : IComponentData { }
// метка включает системы этой практики через requireforupdate сама структура не создает singleton единственность обеспечивает сцена
public struct Practice4Config : IComponentData { }
// компонент зоны хранит float damagepersecond то есть число единиц урона за секунду public позволяет другим системам читать поле
public struct DamageZoneData : IComponentData { public float DamagePerSecond; }
// объявляем компонент результатов проверки пола и счетчиков для интерфейса и автоматического теста
public struct GroundProbeData : IComponentData
// открываем блок предыдущего объявления или условия
{
    // bool хранит true или false здесь true означает что последний луч обнаружил пол
    public bool HasGround;
    // true означает что расстояние до центра цели не больше stoppingdistance
    public bool AtTarget;
    // int хранит целое число здесь считаем выполненные проверки лучом для данного юнита
    public int CastCount;
    // float3 содержит x y z точки попадания читать эту точку имеет смысл только при hasground равном true
    public float3 HitPosition;
    // число обработанных пересечений юнита с опасной зоной это не число уникальных входов в зону
    public int TriggerSteps;
// закрываем текущий блок фигурные скобки задают границы области кода
}

// static class объединяет константы фильтров без создания экземпляров это обычный класс csharp а не компонент ecs
public static class Pr4_Layers
// открываем блок предыдущего объявления или условия
{
    // const задает неизменяемое значение uint это беззнаковое целое суффикс u задает uint маска пола 1 имеет двоичный вид 0001
    public const uint Ground = 1u;
    // маска юнита 2 имеет двоичный вид 0010 каждый тип получает отдельный бит
    public const uint Unit = 2u;
    // маска зоны 4 имеет двоичный вид 0100 она не совпадает с масками пола и юнита
    public const uint Zone = 4u;
    // маска луча 8 имеет двоичный вид 1000 луч использует фильтр как отдельный участник запроса
    public const uint Probe = 8u;
// закрываем текущий блок фигурные скобки задают границы области кода
}
