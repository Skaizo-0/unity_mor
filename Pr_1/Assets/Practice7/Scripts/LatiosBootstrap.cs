using Latios;
using Latios.Authoring;
using Unity.Entities;

#if !LATIOS_TRANSFORMS_UNITY
#error The currently active Latios Framework Bootstrap requires LATIOS_TRANSFORMS_UNITY to be defined for correct operation.
#endif

// бутстрап запекания latios подключает бейкеры kinemation и аддона mecanim v2 как указано в шпаргалке
[UnityEngine.Scripting.Preserve]
public class LatiosBakingBootstrap : ICustomBakingBootstrap
{
    public void InitializeBakingForAllWorlds(ref CustomBakingBootstrapContext context)
    {
        // подключаем запекание скелетов и клипов kinemation
        Latios.Kinemation.Authoring.KinemationBakingBootstrap.InstallKinemation(ref context);
#if LATIOS_ADDON_MECANIM_V2
        // подключаем запекание аддона mecanim v2 из шпаргалки
        Latios.Mecanim.Authoring.MecanimBakingBootstrap.InstallMecanimAddon(ref context);
#endif
        Latios.Unika.Authoring.UnikaBakingBootstrap.InstallUnikaEntitySerialization(ref context);
    }
}

// бутстрап редакторского мира позволяет видеть запеченные компоненты kinemation в предпросмотре subscene
[UnityEngine.Scripting.Preserve]
public class LatiosEditorBootstrap : ICustomEditorBootstrap
{
    public World Initialize(string defaultEditorWorldName)
    {
        var world = new LatiosWorld(defaultEditorWorldName, WorldFlags.Editor);

        var systems = DefaultWorldInitialization.GetAllSystemTypeIndices(WorldSystemFilterFlags.Default, true);
        BootstrapTools.InjectUnitySystems(systems, world, world.simulationSystemGroup);

        Latios.Kinemation.KinemationBootstrap.InstallKinemation(world);
        Latios.Calligraphics.CalligraphicsBootstrap.InstallCalligraphics(world);

        BootstrapTools.InjectUserSystems(systems, world, world.simulationSystemGroup);
        return world;
    }
}

// основной бутстрап unity transforms injection workflow сохраняет работу всех прошлых практик и добавляет анимации latios
[UnityEngine.Scripting.Preserve]
public class LatiosBootstrap : ICustomBootstrap
{
    public bool Initialize(string defaultWorldName)
    {
        var world = new LatiosWorld(defaultWorldName);
        World.DefaultGameObjectInjectionWorld = world;

        var systems = DefaultWorldInitialization.GetAllSystemTypeIndices(WorldSystemFilterFlags.Default);
        BootstrapTools.InjectUnitySystems(systems, world, world.simulationSystemGroup);

        Latios.Myri.MyriBootstrap.InstallMyri(world);
        // подключаем рантайм системы скелетного скиннинга и деформации kinemation
        Latios.Kinemation.KinemationBootstrap.InstallKinemation(world);
#if LATIOS_ADDON_MECANIM_V2
        // подключаем рантайм системы аддона mecanim v2 как показано в методичке
        Latios.Mecanim.MecanimBootstrap.InstallMecanimAddon(world);
#endif
        Latios.Calligraphics.CalligraphicsBootstrap.InstallCalligraphics(world);
        Latios.Unika.UnikaBootstrap.InstallUnikaEntitySerialization(world);
        Latios.LifeFX.LifeFXBootstrap.InstallLifeFX(world);

        // внедряем все пользовательские системы практик 1-7 в общий мир
        BootstrapTools.InjectUserSystems(systems, world, world.simulationSystemGroup);

        world.initializationSystemGroup.SortSystems();
        world.simulationSystemGroup.SortSystems();
        world.presentationSystemGroup.SortSystems();

        ScriptBehaviourUpdateOrder.AppendWorldToCurrentPlayerLoop(world);
        return true;
    }
}
