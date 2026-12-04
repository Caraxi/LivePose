using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using LivePose.Config;
using LivePose.Core;
using LivePose.Entities;
using LivePose.Files;
using LivePose.Game.Actor;
using LivePose.Game.Chat;
using LivePose.Game.Core;
using LivePose.Game.GPose;
using LivePose.Game.Posing;
using LivePose.IPC;
using LivePose.Library;
using LivePose.Library.Sources;
using LivePose.Resources;
using LivePose.UI;
using LivePose.UI.Controls.Stateless;
using LivePose.UI.Windows;
using LivePose.UI.Windows.Specialized;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using LivePose.Capabilities.Actor;
using LivePose.Capabilities.Core;
using LivePose.Capabilities.Posing;
using LivePose.Entities.Core;
using OneOf;

namespace LivePose;

public class LivePose : IDisposable {
    public static string Name { get; private set; } = "LivePose";
    
    private static ServiceProvider? _services = null;
    public static IPluginLog Log { get; private set; } = null!;
    public static IFramework Framework { get; private set; } = null!;

    public LivePose(IDalamudPluginInterface pluginInterface, string name = "LivePose") {
        Name = name;
        Initialize(pluginInterface);
    }
    
    private void Initialize(IDalamudPluginInterface pluginInterface) {
        
        // Setup dalamud services
        var dalamudServices = new DalamudServices(pluginInterface);
        Log = dalamudServices.Log;
        Framework = dalamudServices.Framework;

        dalamudServices.Framework.RunOnTick(() =>
        {
            var stopwatch = new Stopwatch();
            stopwatch.Start();
            Log.Info($"Starting {Name}...");

            try
            {
                // Setup plugin services
                var serviceCollection = SetupServices(dalamudServices);

                _services = serviceCollection.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });

                // Initialize the singletons
                foreach(var service in serviceCollection)
                {
                    if(service.Lifetime == ServiceLifetime.Singleton)
                    {
                        Log.Debug($"Initializing {service.ServiceType}...");
                        _services.GetRequiredService(service.ServiceType);
                    }
                }

                // Setup default entities
                Log.Debug($"Setting up default entitites...");
                _services.GetRequiredService<EntityActorManager>().AttachContainer();
                

                // Trigger GPose events to ensure the plugin is in the correct state
                Log.Debug($"Triggering initial GPose state...");
                _services.GetRequiredService<GPoseService>().TriggerGPoseChange();

                Log.Info($"Started {Name} in {stopwatch.ElapsedMilliseconds}ms");


                _services.GetService<GPoseService>()!.FakeGPose = !dalamudServices.ClientState.IsGPosing;

            }
            catch(Exception e)
            {
                Log.Error(e, $"Failed to start {Name} in {stopwatch.ElapsedMilliseconds}ms");
                _services?.Dispose();
                throw;
            }
        }, delayTicks: 2); // TODO: Why do we need to wait several frames for some users?
    }

    private static ServiceCollection SetupServices(DalamudServices dalamudServices)
    {
        ServiceCollection serviceCollection = new();

        // Dalamud
        serviceCollection.AddSingleton(dalamudServices.PluginInterface);
        serviceCollection.AddSingleton(dalamudServices.Framework);
        serviceCollection.AddSingleton(dalamudServices.GameInteropProvider);
        serviceCollection.AddSingleton(dalamudServices.ClientState);
        serviceCollection.AddSingleton(dalamudServices.SigScanner);
        serviceCollection.AddSingleton(dalamudServices.ObjectTable);
        serviceCollection.AddSingleton(dalamudServices.DataManager);
        serviceCollection.AddSingleton(dalamudServices.CommandManager);
        serviceCollection.AddSingleton(dalamudServices.TargetManager);
        serviceCollection.AddSingleton(dalamudServices.TextureProvider);
        serviceCollection.AddSingleton(dalamudServices.Log);
        serviceCollection.AddSingleton(dalamudServices.ChatGui);
        serviceCollection.AddSingleton(dalamudServices.Conditions);
        serviceCollection.AddSingleton(dalamudServices.GameConfig);
        serviceCollection.AddSingleton(dalamudServices.GameGui);
        serviceCollection.AddSingleton(dalamudServices.PlayerState);
        
        serviceCollection.AddSingleton<FakePoseService>();
        
        // Core / Misc
        serviceCollection.AddSingleton<DalamudService>();
        serviceCollection.AddSingleton<ConfigurationService>();
        serviceCollection.AddSingleton<ResourceProvider>();
        serviceCollection.AddSingleton<GameDataProvider>();
        serviceCollection.AddSingleton<HistoryService>();
        serviceCollection.AddSingleton<TimelineIdentification>();

        // IPC
        serviceCollection.AddSingleton<IpcService>();
        serviceCollection.AddSingleton<HeelsService>();
        serviceCollection.AddSingleton<BrioService>();
		serviceCollection.AddSingleton<KtisisService>();

        // Entity
        serviceCollection.AddSingleton<EntityManager>();
        serviceCollection.AddSingleton<EntityActorManager>();

        // Game
        serviceCollection.AddSingleton<ActionTimelineService>();
        serviceCollection.AddSingleton<GPoseService>();
        
        serviceCollection.AddSingleton<SkeletonService>();
        serviceCollection.AddSingleton<PosingService>();
        serviceCollection.AddSingleton<IKService>();
        serviceCollection.AddSingleton<ObjectMonitorService>();

        // Library
        serviceCollection.AddSingleton<FileTypeInfoBase, CMToolPoseFileInfo>();
        serviceCollection.AddSingleton<FileTypeInfoBase, PoseFileInfo>();
        serviceCollection.AddSingleton<FileTypeInfoBase, LivePoseFileInfo>();
        serviceCollection.AddSingleton<FileService>();

        serviceCollection.AddSingleton<SourceBase, GameDataNpcSource>();
        serviceCollection.AddSingleton<SourceBase, GameDataMountSource>();
        serviceCollection.AddSingleton<SourceBase, GameDataOrnamentSource>();
        serviceCollection.AddSingleton<SourceBase, GameDataCompanionSource>();

        serviceCollection.AddSingleton<LibraryManager>();

        // UI
        serviceCollection.AddSingleton<UIManager>();
        serviceCollection.AddSingleton<DebugWindow>();
        serviceCollection.AddSingleton<SavedPoseWindow>();
        serviceCollection.AddSingleton<SettingsWindow>();
        serviceCollection.AddSingleton<LibraryWindow>();
        serviceCollection.AddSingleton<PosingOverlayWindow>();
        serviceCollection.AddSingleton<PosingOverlayToolbarWindow>();
        serviceCollection.AddSingleton<PosingTransformWindow>();
        serviceCollection.AddSingleton<PosingGraphicalWindow>();

        return serviceCollection;
    }

    public static bool TryGetService<T>(out T Tvalue) where T : notnull
    {
        if(_services is not null)
        {
            try
            {
                Tvalue = _services.GetRequiredService<T>();
                return true;
            }
            catch
            {
            }
        }

        Tvalue = default!;
        return false;
    }

    public void Dispose()
    {
        _services?.Dispose();
    }

    public void ToggleOverlay() {
        if(!TryGetService<IObjectTable>(out var objectTable)) return;
        if(objectTable.LocalPlayer == null) return;
        if(!TryGetService<EntityManager>(out var manager)) return;
        if(!manager.TryGetEntity(new EntityId(objectTable.LocalPlayer), out var entity)) return;
        if(!entity.TryGetCapability<PosingCapability>(out var posingCapability)) return;
        manager.SetSelectedEntity(entity);
        posingCapability.OverlayOpen = !posingCapability.OverlayOpen;
    }

    public void ToggleDebugWindow() {
        if(!TryGetService<DebugWindow>(out var debugWindow)) return;
        debugWindow.Toggle();
    }


    private bool TryGetCapability<T>([NotNullWhen(true)] out T? capability) where T : Capability {
        capability = null;
        if(!TryGetService<IObjectTable>(out var objectTable)) return false;
        if(objectTable.LocalPlayer == null) return false;;
        if(!TryGetService<EntityManager>(out var manager)) return false;;
        if(!manager.TryGetEntity(new EntityId(objectTable.LocalPlayer), out var entity)) return false;
        return entity.TryGetCapability<T>(out capability);
    }
    
    public void ProcessCommand(string baseCommand, List<string> args) {
        var chatGui = TryGetService<IChatGui>(out var s) ? s : null;
        
        if (args.Count < 1) {
            ToggleOverlay();
        } else {
            switch (args[0].ToLowerInvariant()) {
                case "speed":

                    if(!TryGetCapability<ActionTimelineCapability>(out var atc)) {
                        chatGui?.PrintError("Command unavailable", "LivePose");
                        return;
                    }

                    float speed = 100;
                    
                    
                    
                    if(args.Count > 1) {

                        if(args[1].Equals("togglefreeze", StringComparison.InvariantCultureIgnoreCase)) {
                            speed = atc.SpeedMultiplierOverride == 0 ? 100 : 0;
                        } else if(args[1].EndsWith('%')) {
                            float.TryParse(args[1][1..^1], out speed);
                        } else {
                            float.TryParse(args[1], out speed);
                        }
                        
                    }
                    
                    
                    
                    atc.SetOverallSpeedOverride(speed / 100f);
                    if (!args.Contains("silent", StringComparer.InvariantCultureIgnoreCase)) {
                        chatGui?.Print($"Animation Speed set to {(atc.SpeedMultiplierOverride ?? 1) * 100}%", "LivePose");
                    };

                    break;

                case "load": {

                    void ShowHelp() {
                        chatGui?.Print($"{baseCommand} load <body|expression> <filePath>", "LivePose");
                    }

                    if(args.Count < 3) {
                        ShowHelp();
                        break;
                    }


                    if(!TryGetCapability<PosingCapability>(out var pc)) {
                        chatGui?.PrintError("Command unavailable", "LivePose");
                        return;
                    }


                    var type = args[1].ToLowerInvariant() switch
                    {
                        "b" or "body" => "body",
                        "e" or "expression" => "expression",
                        _ => "invalid"
                    };


                    if(type is not ("body" or "expression")) {
                        chatGui?.PrintError($"'{type}' is a valid option. (body, expression)", "LivePose");
                        break;
                    }

                    var path = args[2].StartsWith("\"") && args[2].EndsWith("\"") ? args[2][1..^1] : args[2];


                    try {
                        if(!File.Exists(path)) {
                            chatGui?.PrintError($"Pose file '{path}' does not exist", "LivePose");
                            break;
                        }

                        OneOf<PoseFile, CMToolPoseFile, LivePoseFile> poseFile;

                        if(path.EndsWith(".pose")) {
                            poseFile = ResourceProvider.Instance.GetFileDocument<PoseFile>(path);
                        } else if(path.EndsWith(".livepose")) {
                            poseFile = ResourceProvider.Instance.GetFileDocument<LivePoseFile>(path);
                        } else if(path.EndsWith(".cmp")) {
                            poseFile = ResourceProvider.Instance.GetFileDocument<CMToolPoseFile>(path);
                        } else {
                            chatGui?.PrintError($"'{path}' is not a valid pose file", "LivePose");
                            break;
                        }


                        pc.ImportPose(poseFile, asExpression: type == "expression", asBody: type == "body");

                    } catch(Exception ex) {
                        chatGui?.PrintError(ex.Message, "LivePose");
                    }



                    break;
                }
                case "reset": {
                    if(!TryGetCapability<PosingCapability>(out var pc)) {
                        chatGui?.PrintError("Command unavailable", "LivePose");
                        return;
                    }

                    var type = args.Count >= 2 ? args[1].ToLowerInvariant() : "all";
                    
                    switch(type) {
                        case "all" or "a":
                            pc.SkeletonPosing.PoseInfo.Clear(pc.SkeletonPosing.FilterBodyBones);
                            pc.SkeletonPosing.PoseInfo.Clear(pc.SkeletonPosing.FilterFaceBones);
                            pc.SkeletonPosing.PoseInfo.Clear(b => b.Slot == PoseInfoSlot.Minion);
                            break;
                        case "body" or "b":
                            pc.SkeletonPosing.PoseInfo.Clear(pc.SkeletonPosing.FilterBodyBones);
                            break;
                        case "face" or "f" or "expression" or "e":
                            pc.SkeletonPosing.PoseInfo.Clear(pc.SkeletonPosing.FilterFaceBones);
                            break;
                        case "minion" or "m":
                            pc.SkeletonPosing.PoseInfo.Clear(b => b.Slot == PoseInfoSlot.Minion);
                            break;
                    }
                    
                    break;
                }
                    
                case "debug":
                    ToggleDebugWindow();
                    break;
                default:
                    ToggleOverlay();
                    break;
            }
        }
    }
    
}
