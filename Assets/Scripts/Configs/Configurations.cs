using System;
using Object = System.Object;
using System.IO;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public static class Configurations
{
    // Settings
    public static bool FULLBRIGHT = false;
    // Admin option: shows the "Debug" button in Character Creation, which instantly creates a default character and joins the world (see CharacterCreationMenu.CreateDebugCharacter)
    public static bool DEBUG_MODE = false;
    public static ulong accountID;
    public static int music2DVolume;
    public static int music3DVolume;
    public static int sfx2DVolume;
    public static int sfx3DVolume;
    public static int voice2DVolume;
    public static int voice3DVolume;
    public static int ambienceVolume;
    public static bool subtitlesOn;
    public static int fieldOfView;
    // "Foliage Distance" Video option, 0 to 100: from 20% to 100% of Render Distance * chunk width, where Foliage stops being drawn (see FoliageRenderer.RefreshDistance)
    public static int foliageRenderDistance;
    // "Particles" Video option: whether the Particle Emitters run. Read by ChunkLoader.RefreshParticles, when a game session starts and when it changes
    public static bool particlesOn;
    // "Grass Shadows" Video option: whether Foliage (grass blades) casts shadows from the sun and moon. Read every frame by FoliageRenderer.Render
    public static bool grassShadowsOn;
    // "Language" option: code of the language the game is shown in (a folder of Resources/Localization, see Localization)
    public static string language = Localization.DEFAULT_LANGUAGE;
    // Display Video options, applied by GraphicsSettingsApplier.ApplyDisplay when the Menu opens and when Options is saved
    // "Window Mode": a GraphicsSettingsApplier.WINDOW_* value (0 Fullscreen, 1 Borderless, 2 Windowed)
    public static int windowMode;
    // "Resolution": width and height in pixels and refresh rate in Hz. 0 means the monitor's own (native) resolution and refresh rate
    public static int resolutionWidth;
    public static int resolutionHeight;
    public static int refreshRate;
    // "VSync": waits for the monitor's refresh. While on, the FPS Limit has no effect
    public static bool vsyncOn;
    // "FPS Limit": the highest frame rate while VSync is off, 0 for no limit
    public static int fpsCap;
    // "Brightness", -100 to 100: hundredths of an EV added to the game's exposure (100 is twice as bright). Read by AmbientHandler when a game starts
    public static int brightness;
    // Graphics tab quality options, applied by GraphicsSettingsApplier.ApplyQuality when a game starts and when they change. Levels and presets are in GraphicsQuality
    // "Preset": GraphicsQuality.PRESET_* value. Always worked out from the six options below when config.cfg is read (see GraphicsQuality.PresetOf)
    public static int graphicsPreset;
    // "Shadows": 0 Low to 3 Ultra (never off)
    public static int shadowQuality;
    // "Ambient Occlusion" and "Reflections": 0 Off, 1 Low, 2 Medium, 3 High
    public static int ambientOcclusion;
    public static int reflections;
    // "Fog Quality": 0 Low, 1 Medium, 2 High
    public static int fogQuality;
    // "Anti-Aliasing": 0 Off, 1 FXAA, 2 SMAA, 3 TAA
    public static int antiAliasing;
    // "Post-processing": 0 Low, 1 High
    public static int postProcessing;
    // "Render Scale": percentage of the resolution the world is drawn at, 50 to 100. Not part of the presets
    public static int renderScale = GraphicsSettingsApplier.FULL_RENDER_SCALE;
    // "UI Theme": code of the look of the journal and the hotbars (a folder of Resources/UI/Themes, see UITheme). Not part of the presets
    public static string uiTheme = UITheme.DEFAULT_THEME;

    // Config File
    private static bool firstRun = true;
    private static string configFilePath;
    private static Stream file;
    private static Dictionary<string, DATATYPE> arguments = new Dictionary<string, DATATYPE>();
    private static Dictionary<string, Object> defaults = new Dictionary<string, Object>();
    private static HashSet<string> allArguments = new HashSet<string>();
    private static HashSet<string> readArguments = new HashSet<string>();


    private static void Start(){
        Configurations.AddToDictEntry("accountID", DATATYPE.ULONG, (Object)0UL);
        Configurations.AddToDictEntry("fullbright", DATATYPE.BOOL, (Object)false);
        Configurations.AddToDictEntry("debug_mode", DATATYPE.BOOL, (Object)false);
        Configurations.AddToDictEntry("render_distance", DATATYPE.INT, (Object)5);
        Configurations.AddToDictEntry("2d_music_volume", DATATYPE.INT, (Object)100);
        Configurations.AddToDictEntry("3d_music_volume", DATATYPE.INT, (Object)100);
        Configurations.AddToDictEntry("2d_sfx_volume", DATATYPE.INT, (Object)100);
        Configurations.AddToDictEntry("3d_sfx_volume", DATATYPE.INT, (Object)100);
        Configurations.AddToDictEntry("2d_voice_volume", DATATYPE.INT, (Object)100);
        Configurations.AddToDictEntry("3d_voice_volume", DATATYPE.INT, (Object)100);
        Configurations.AddToDictEntry("ambience_volume", DATATYPE.INT, (Object)100);
        Configurations.AddToDictEntry("subtitles", DATATYPE.BOOL, (Object)true);
        Configurations.AddToDictEntry("fov", DATATYPE.INT, (Object)60);
        Configurations.AddToDictEntry("foliage_render_distance", DATATYPE.INT, (Object)50);
        Configurations.AddToDictEntry("particles", DATATYPE.BOOL, (Object)true);
        Configurations.AddToDictEntry("grass_shadows", DATATYPE.BOOL, (Object)true);
        Configurations.AddToDictEntry("language", DATATYPE.STRING, (Object)Localization.DEFAULT_LANGUAGE);
        Configurations.AddToDictEntry("window_mode", DATATYPE.INT, (Object)GraphicsSettingsApplier.WINDOW_BORDERLESS);
        Configurations.AddToDictEntry("resolution_width", DATATYPE.INT, (Object)0);
        Configurations.AddToDictEntry("resolution_height", DATATYPE.INT, (Object)0);
        Configurations.AddToDictEntry("refresh_rate", DATATYPE.INT, (Object)0);
        Configurations.AddToDictEntry("vsync", DATATYPE.BOOL, (Object)false);
        Configurations.AddToDictEntry("fps_cap", DATATYPE.INT, (Object)0);
        Configurations.AddToDictEntry("brightness", DATATYPE.INT, (Object)0);
        // The quality defaults are the Ultra preset (the game's look before these options existed, with High AO and TAA). A new install picks its own (see LoadConfigFile)
        Configurations.AddToDictEntry("graphics_preset", DATATYPE.INT, (Object)GraphicsQuality.PRESET_ULTRA);
        Configurations.AddToDictEntry("shadow_quality", DATATYPE.INT, (Object)3);
        Configurations.AddToDictEntry("ambient_occlusion", DATATYPE.INT, (Object)3);
        Configurations.AddToDictEntry("reflections", DATATYPE.INT, (Object)3);
        Configurations.AddToDictEntry("fog_quality", DATATYPE.INT, (Object)2);
        Configurations.AddToDictEntry("anti_aliasing", DATATYPE.INT, (Object)GraphicsQuality.AA_TAA);
        Configurations.AddToDictEntry("post_processing", DATATYPE.INT, (Object)1);
        Configurations.AddToDictEntry("render_scale", DATATYPE.INT, (Object)GraphicsSettingsApplier.FULL_RENDER_SCALE);
        Configurations.AddToDictEntry("ui_theme", DATATYPE.STRING, (Object)UITheme.DEFAULT_THEME);
        Configurations.firstRun = false;
    }


    public static void SetFoliageRenderDistance(int percentage){
        Configurations.foliageRenderDistance = Mathf.Clamp(percentage, 0, 100);
    }

    // A value that isn't a window mode (a typo in config.cfg) becomes Borderless
    public static void SetWindowMode(int mode){
        if(mode < GraphicsSettingsApplier.WINDOW_FULLSCREEN || mode > GraphicsSettingsApplier.WINDOW_WINDOWED)
            mode = GraphicsSettingsApplier.WINDOW_BORDERLESS;

        Configurations.windowMode = mode;
    }

    public static void SetFPSCap(int cap){
        Configurations.fpsCap = Mathf.Max(0, cap);
    }

    public static void SetBrightness(int value){
        Configurations.brightness = Mathf.Clamp(value, -100, 100);
    }

    public static void SetShadowQuality(int level){Configurations.shadowQuality = GraphicsQuality.ClampLevel(level, GraphicsQuality.SHADOW_LEVELS);}
    public static void SetAmbientOcclusion(int level){Configurations.ambientOcclusion = GraphicsQuality.ClampLevel(level, GraphicsQuality.AO_LEVELS);}
    public static void SetReflections(int level){Configurations.reflections = GraphicsQuality.ClampLevel(level, GraphicsQuality.REFLECTION_LEVELS);}
    public static void SetFogQuality(int level){Configurations.fogQuality = GraphicsQuality.ClampLevel(level, GraphicsQuality.FOG_LEVELS);}
    public static void SetAntiAliasing(int level){Configurations.antiAliasing = GraphicsQuality.ClampLevel(level, GraphicsQuality.AA_LEVELS);}
    public static void SetPostProcessing(int level){Configurations.postProcessing = GraphicsQuality.ClampLevel(level, GraphicsQuality.POST_LEVELS);}
    public static void SetRenderScale(int percentage){Configurations.renderScale = Mathf.Clamp(percentage, GraphicsSettingsApplier.MIN_RENDER_SCALE, GraphicsSettingsApplier.FULL_RENDER_SCALE);}

    // Shows the game in a language. A code that isn't in LANGUAGE_LIST (a deleted language, a typo in config.cfg) becomes English.
    // Without the Loader (a scene opened directly in the Editor) no language is loaded, so the code is kept as it is
    public static void SetLanguage(string code){
        if(string.IsNullOrEmpty(code) || (Localization.IsLoaded() && !Localization.HasLanguage(code)))
            code = Localization.DEFAULT_LANGUAGE;

        Configurations.language = code;
        Localization.SetLanguage(code);
    }

    // A code that isn't in THEME_LIST (a deleted theme, a typo in config.cfg) becomes the default theme
    public static void SetUITheme(string code){
        if(!UITheme.HasTheme(code))
            code = UITheme.DEFAULT_THEME;

        Configurations.uiTheme = code;
        UITheme.SetTheme(code);
    }

    public static int GetFullbright(){
        if(Configurations.FULLBRIGHT)
            return 1;
        else
            return 0;
    }

    public static void LoadConfigFile(){
        if(firstRun)
            Configurations.Start();

        Configurations.configFilePath = EnvironmentVariablesCentral.clientExeDir + "\\" + "config.cfg";

        if(!File.Exists(Configurations.configFilePath)){
            GenerateConfigFile();

            // A new install picks a quality preset that suits its graphics card. Existing files keep their settings (or Ultra, when they predate them)
            GraphicsQuality.AutoDetect();
            SaveConfigFile();
        }
        else{
            ParseConfigFile();
        }

        Configurations.graphicsPreset = GraphicsQuality.PresetOf();

        // The keys have their own file, but they're loaded, saved and undone with the other settings
        KeyBinds.Load();
    }

    public static void SaveConfigFile(){
        Configurations.file = File.Open(Configurations.configFilePath, FileMode.Open);

        Configurations.file.SetLength(0);
        CreateUlongField("accountID", accountID);
        CreateBoolField("fullbright", FULLBRIGHT);
        CreateBoolField("debug_mode", DEBUG_MODE);
        CreateIntField("render_distance", World.renderDistance);
        CreateIntField("2d_music_volume", music2DVolume);
        CreateIntField("3d_music_volume", music3DVolume);
        CreateIntField("2d_sfx_volume", sfx2DVolume);
        CreateIntField("3d_sfx_volume", sfx3DVolume);
        CreateIntField("2d_voice_volume", voice2DVolume);
        CreateIntField("3d_voice_volume", voice3DVolume);
        CreateIntField("ambience_volume", ambienceVolume);
        CreateBoolField("subtitles", subtitlesOn);
        CreateIntField("fov", fieldOfView);
        CreateIntField("foliage_render_distance", foliageRenderDistance);
        CreateBoolField("particles", particlesOn);
        CreateBoolField("grass_shadows", grassShadowsOn);
        CreateStringField("language", language);
        CreateIntField("window_mode", windowMode);
        CreateIntField("resolution_width", resolutionWidth);
        CreateIntField("resolution_height", resolutionHeight);
        CreateIntField("refresh_rate", refreshRate);
        CreateBoolField("vsync", vsyncOn);
        CreateIntField("fps_cap", fpsCap);
        CreateIntField("brightness", brightness);
        CreateIntField("graphics_preset", graphicsPreset);
        CreateIntField("shadow_quality", shadowQuality);
        CreateIntField("ambient_occlusion", ambientOcclusion);
        CreateIntField("reflections", reflections);
        CreateIntField("fog_quality", fogQuality);
        CreateIntField("anti_aliasing", antiAliasing);
        CreateIntField("post_processing", postProcessing);
        CreateIntField("render_scale", renderScale);
        CreateStringField("ui_theme", uiTheme);

        Configurations.file.Close();
        KeyBinds.Save();
    }

    private static void GenerateConfigFile(){
        Configurations.file = File.Open(Configurations.configFilePath, FileMode.Create);

        foreach(string entry in arguments.Keys){
            GenerateConfigFile(entry);
        }

        Configurations.file.Close();
    }

    private static void GenerateConfigFile(string entry){
        switch(arguments[entry]){
            case DATATYPE.STRING:
                CreateStringField(entry, (string)defaults[entry]);
                break;
            case DATATYPE.ULONG:
                CreateUlongField(entry, (ulong)defaults[entry]);
                break;
            case DATATYPE.BOOL:
                CreateBoolField(entry, (bool)defaults[entry]);
                break;
            case DATATYPE.INT:
                CreateIntField(entry, (int)defaults[entry]);
                break;
            default:
                break;
        }        

        HandleConfigDefaults(entry);
    }

    private static void ParseConfigFile(){
        string[] separatedEntries;
        string[] entries = File.ReadAllLines(Configurations.configFilePath);

        for(int i=0; i < entries.Length; i++){
            if(entries[i] == "")
                continue;

            if(!entries[i].Contains(':'))
                continue;

            separatedEntries = entries[i].Split(':');
            
            HandleConfigField(separatedEntries[0], separatedEntries[1]);

            if(allArguments.Contains(separatedEntries[0]))
                readArguments.Add(separatedEntries[0]);
        }

        if(!readArguments.Equals(allArguments))
            FillInMissingConfig();

        readArguments.Clear();
    }

    private static void FillInMissingConfig(){
        Configurations.file = File.Open(Configurations.configFilePath, FileMode.Open);
        Configurations.file.Seek(0, SeekOrigin.End);

        foreach(string arg in allArguments){
            if(!readArguments.Contains(arg)){
                GenerateConfigFile(arg);
            }
        }

        Configurations.file.Close();
    }

    private static void HandleConfigDefaults(string entry){
        // Handles fields
        switch(entry){
            case "accountID":
                Configurations.accountID = (ulong)defaults[entry];
                break;
            case "fullbright":
                Configurations.FULLBRIGHT = (bool)defaults[entry];
                break;
            case "debug_mode":
                Configurations.DEBUG_MODE = (bool)defaults[entry];
                break;
            case "render_distance":
                World.SetRenderDistance((int)defaults[entry]);
                break;
            case "2d_music_volume":
                Configurations.music2DVolume = (int)defaults[entry];
                break;
            case "3d_music_volume":
                Configurations.music3DVolume = (int)defaults[entry];
                break;
            case "2d_sfx_volume":
                Configurations.sfx2DVolume = (int)defaults[entry];
                break;
            case "3d_sfx_volume":
                Configurations.sfx3DVolume = (int)defaults[entry];
                break;
            case "2d_voice_volume":
                Configurations.voice2DVolume = (int)defaults[entry];
                break;
            case "3d_voice_volume":
                Configurations.voice3DVolume = (int)defaults[entry];
                break;
            case "ambience_volume":
                Configurations.ambienceVolume = (int)defaults[entry];
                break;
            case "subtitles":
                Configurations.subtitlesOn = (bool)defaults[entry];
                break;
            case "fov":
                Configurations.fieldOfView = (int)defaults[entry];
                break;
            case "foliage_render_distance":
                Configurations.SetFoliageRenderDistance((int)defaults[entry]);
                break;
            case "particles":
                Configurations.particlesOn = (bool)defaults[entry];
                break;
            case "grass_shadows":
                Configurations.grassShadowsOn = (bool)defaults[entry];
                break;
            case "language":
                Configurations.SetLanguage((string)defaults[entry]);
                break;
            case "window_mode":
                Configurations.SetWindowMode((int)defaults[entry]);
                break;
            case "resolution_width":
                Configurations.resolutionWidth = (int)defaults[entry];
                break;
            case "resolution_height":
                Configurations.resolutionHeight = (int)defaults[entry];
                break;
            case "refresh_rate":
                Configurations.refreshRate = (int)defaults[entry];
                break;
            case "vsync":
                Configurations.vsyncOn = (bool)defaults[entry];
                break;
            case "fps_cap":
                Configurations.SetFPSCap((int)defaults[entry]);
                break;
            case "brightness":
                Configurations.SetBrightness((int)defaults[entry]);
                break;
            case "graphics_preset":
                Configurations.graphicsPreset = (int)defaults[entry];
                break;
            case "shadow_quality":
                Configurations.SetShadowQuality((int)defaults[entry]);
                break;
            case "ambient_occlusion":
                Configurations.SetAmbientOcclusion((int)defaults[entry]);
                break;
            case "reflections":
                Configurations.SetReflections((int)defaults[entry]);
                break;
            case "fog_quality":
                Configurations.SetFogQuality((int)defaults[entry]);
                break;
            case "anti_aliasing":
                Configurations.SetAntiAliasing((int)defaults[entry]);
                break;
            case "post_processing":
                Configurations.SetPostProcessing((int)defaults[entry]);
                break;
            case "render_scale":
                Configurations.SetRenderScale((int)defaults[entry]);
                break;
            case "ui_theme":
                Configurations.SetUITheme((string)defaults[entry]);
                break;
            default:
                break;
        }
    }

    private static void HandleConfigField(string entry, string value){
        // Handles fields
        switch(entry){
            case "accountID":
                Configurations.accountID = ReadUlongField(value);
                break;
            case "fullbright":
                Configurations.FULLBRIGHT = ReadBoolField(value);
                break;
            case "debug_mode":
                Configurations.DEBUG_MODE = ReadBoolField(value);
                break;
            case "render_distance":
                World.SetRenderDistance(ReadIntField(value));
                break;
            case "2d_music_volume":
                Configurations.music2DVolume = ReadIntField(value);
                break;
            case "3d_music_volume":
                Configurations.music3DVolume = ReadIntField(value);
                break;
            case "2d_sfx_volume":
                Configurations.sfx2DVolume = ReadIntField(value);
                break;
            case "3d_sfx_volume":
                Configurations.sfx3DVolume = ReadIntField(value);
                break;
            case "2d_voice_volume":
                Configurations.voice2DVolume = ReadIntField(value);
                break;
            case "3d_voice_volume":
                Configurations.voice3DVolume = ReadIntField(value);
                break;
            case "ambience_volume":
                Configurations.ambienceVolume = ReadIntField(value);
                break;
            case "subtitles":
                Configurations.subtitlesOn = ReadBoolField(value);
                break;
            case "fov":
                Configurations.fieldOfView = ReadIntField(value);
                break;
            case "foliage_render_distance":
                Configurations.SetFoliageRenderDistance(ReadIntField(value));
                break;
            case "particles":
                Configurations.particlesOn = ReadBoolField(value);
                break;
            case "grass_shadows":
                Configurations.grassShadowsOn = ReadBoolField(value);
                break;
            case "language":
                Configurations.SetLanguage(ReadStringField(value).Trim());
                break;
            case "window_mode":
                Configurations.SetWindowMode(ReadIntField(value));
                break;
            case "resolution_width":
                Configurations.resolutionWidth = Mathf.Max(0, ReadIntField(value));
                break;
            case "resolution_height":
                Configurations.resolutionHeight = Mathf.Max(0, ReadIntField(value));
                break;
            case "refresh_rate":
                Configurations.refreshRate = Mathf.Max(0, ReadIntField(value));
                break;
            case "vsync":
                Configurations.vsyncOn = ReadBoolField(value);
                break;
            case "fps_cap":
                Configurations.SetFPSCap(ReadIntField(value));
                break;
            case "brightness":
                Configurations.SetBrightness(ReadIntField(value));
                break;
            case "graphics_preset":
                Configurations.graphicsPreset = ReadIntField(value);
                break;
            case "shadow_quality":
                Configurations.SetShadowQuality(ReadIntField(value));
                break;
            case "ambient_occlusion":
                Configurations.SetAmbientOcclusion(ReadIntField(value));
                break;
            case "reflections":
                Configurations.SetReflections(ReadIntField(value));
                break;
            case "fog_quality":
                Configurations.SetFogQuality(ReadIntField(value));
                break;
            case "anti_aliasing":
                Configurations.SetAntiAliasing(ReadIntField(value));
                break;
            case "post_processing":
                Configurations.SetPostProcessing(ReadIntField(value));
                break;
            case "render_scale":
                Configurations.SetRenderScale(ReadIntField(value));
                break;
            case "ui_theme":
                Configurations.SetUITheme(ReadStringField(value).Trim());
                break;
            default:
                break;
        }
    }

    private static void CreateStringField(string name, string value){
        byte[] nameBytes = Encoding.ASCII.GetBytes(name);
        byte[] valueBytes = Encoding.ASCII.GetBytes(value);

        Configurations.file.Write(nameBytes, 0, nameBytes.Length);
        Configurations.AddSeparator();
        Configurations.file.Write(valueBytes, 0, valueBytes.Length);
        Configurations.AddNewLine();
    }

    private static void CreateIntField(string name, int value){
        byte[] nameBytes = Encoding.ASCII.GetBytes(name);
        byte[] valueBytes = Encoding.ASCII.GetBytes(value.ToString());

        Configurations.file.Write(nameBytes, 0, nameBytes.Length);
        Configurations.AddSeparator();
        Configurations.file.Write(valueBytes, 0, valueBytes.Length);
        Configurations.AddNewLine();       
    }

    private static void CreateUlongField(string name, ulong value){
        byte[] nameBytes = Encoding.ASCII.GetBytes(name);
        byte[] valueBytes = Encoding.ASCII.GetBytes(value.ToString());

        Configurations.file.Write(nameBytes, 0, nameBytes.Length);
        Configurations.AddSeparator();
        Configurations.file.Write(valueBytes, 0, valueBytes.Length);
        Configurations.AddNewLine();        
    }

    private static void CreateBoolField(string name, bool val){
        byte[] nameBytes = Encoding.ASCII.GetBytes(name);
        byte boolVal;
        
        if(val)
            boolVal = 49; // 1 in ASCII
        else
            boolVal = 48; // 0 in ASCII

        Configurations.file.Write(nameBytes, 0, nameBytes.Length);
        Configurations.AddSeparator();
        Configurations.file.WriteByte(boolVal);
        Configurations.AddNewLine();          
    }

    private static string ReadStringField(string value){
        return value;
    }

    private static int ReadIntField(string value){
        try{
            return Convert.ToInt32(value);
        }
        catch{
            return 0;
        }
    }

    private static ulong ReadUlongField(string value){
        try{
            return (ulong)Convert.ToInt64(value);
        }
        catch{
            return 0;
        }
    }

    private static bool ReadBoolField(string value){
        if(value == "0")
            return false;
        return true;
    }

    private static void AddSeparator(){
        byte b = Encoding.ASCII.GetBytes(":")[0];
        Configurations.file.WriteByte(b);
    }

    private static void AddNewLine(){
        byte b = Encoding.ASCII.GetBytes("\n")[0];
        Configurations.file.WriteByte(b);
    }

    private static void AddToDictEntry(string name, DATATYPE type, Object value){
        arguments.Add(name, type);
        defaults.Add(name, value);
        allArguments.Add(name);
    }


    private enum DATATYPE : byte{
        STRING,
        ULONG,
        INT,
        BOOL
    }
}
