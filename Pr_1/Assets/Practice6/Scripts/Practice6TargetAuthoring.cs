using Unity.Entities;
using UnityEngine;

// компонент редактора помечает целевой объект к которому строится flow field
public class Practice6TargetAuthoring : MonoBehaviour
{
    class TargetBaker : Baker<Practice6TargetAuthoring>
    {
        public override void Bake(Practice6TargetAuthoring authoring)
        {
            // флаг dynamic позволяет перемещать цель в рантайме по кнопке для демонстрации перестроения маршрутов
            Entity entity = GetEntity(TransformUsageFlags.Dynamic);
            // вешаем тег цели шестой практики по которому система flow field определяет целевую клетку
            AddComponent<Pr6TargetTag>(entity);
        }
    }
}
