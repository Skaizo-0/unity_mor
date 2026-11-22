using Unity.Entities;
using UnityEngine;

// единственный объект обмена данными размещается в subscene пятой практики
// обычный компонент редактора настраивает данные для baking а не выполняет нажатия кнопок
public class Practice5Authoring : MonoBehaviour
{
    // uint это беззнаковое целое начальное состояние генератора одинаковый seed дает воспроизводимую последовательность позиций
    public uint seed = 12345;

    // baker с параметром practice5authoring запекает настройки именно этого monobehaviour
    class CommandBaker : Baker<Practice5Authoring>
    {
        // override реализует метод запекания a содержит исходные настройки объекта
        public override void Bake(Practice5Authoring a)
        {
            // getentity получает сущность этого объекта none означает что для сущности команд не нужны координаты и рендер
            var entity = GetEntity(TransformUsageFlags.None);
            // добавляем компонент команд остальные неуказанные поля структуры получают false или ноль
            AddComponent(entity, new Practice5Commands
            {
                // тернарный оператор заменяет запрещенный нулевой seed на 1u иначе оставляет настройку new создает генератор dots
                Random = new Unity.Mathematics.Random(a.seed == 0 ? 1u : a.seed)
            });
        }
    }
}
