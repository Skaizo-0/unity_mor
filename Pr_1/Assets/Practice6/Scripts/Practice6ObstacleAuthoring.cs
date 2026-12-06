using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using UnityEngine;

// компонент редактора запекает статические стены препятствия и участки неудобной поверхности для проверки сетки
public class Practice6ObstacleAuthoring : MonoBehaviour
{
    // два типа объектов для навигации непроходимая стена или замедляющее болото с повышенной ценой перехода
    public enum SurfaceKind { WallObstacle, SwampSlowSurface }
    // выбранный тип объекта в инспекторе
    public SurfaceKind kind = SurfaceKind.WallObstacle;
    // размер прямоугольного физического коллайдера объекта в локальных координатах
    public Vector3 boxSize = Vector3.one;

    class ObstacleBaker : Baker<Practice6ObstacleAuthoring>
    {
        public override void Bake(Practice6ObstacleAuthoring authoring)
        {
            // препятствие неподвижно но имеет позицию и меш поэтому используем флаг renderable
            Entity entity = GetEntity(TransformUsageFlags.Renderable);
            // добавляем метку препятствия чтобы система сетки знала сколько коллайдеров должно появиться в collisionworld
            AddComponent<Pr6ObstacleTag>(entity);
            // определяем принадлежность слоя в зависимости от того стена это или болото
            bool isWall = authoring.kind == SurfaceKind.WallObstacle;
            var filter = new CollisionFilter
            {
                // стена получает бит obstacle а болото бит slowsurface
                BelongsTo = isWall ? Pr6Layers.Obstacle : Pr6Layers.SlowSurface,
                // оба типа должны отвечать на проверочные запросы navquery при построении навигационной сетки
                CollidesWith = Pr6Layers.NavQuery,
                GroupIndex = 0
            };
            // создаем физический материал триггера для болота и обычного твердого тела для стены
            var material = Unity.Physics.Material.Default;
            material.CollisionResponse = isWall
                ? CollisionResponsePolicy.Collide
                : CollisionResponsePolicy.RaiseTriggerEvents;
            // создаем неуправляемый коллайдер коробки по заданному размеру для проверок checkbox и boxcast
            var collider = Unity.Physics.BoxCollider.Create(new BoxGeometry
            {
                Center = float3.zero,
                Size = math.max(new float3(0.05f), (float3)authoring.boxSize),
                Orientation = quaternion.identity,
                BevelRadius = 0f
            }, filter, material);
            // регистрируем blob ресурс коллайдера в системе запекания чтобы избежать утечек памяти
            AddBlobAsset(ref collider, out _);
            // прикрепляем коллайдер к сущности и помещаем тело в основной физический мир с индексом 0
            AddComponent(entity, new PhysicsCollider { Value = collider });
            AddSharedComponent(entity, new PhysicsWorldIndex { Value = 0 });
        }
    }
}
