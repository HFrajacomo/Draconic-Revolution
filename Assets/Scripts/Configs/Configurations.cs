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
    public static bool subtitlesOn;
    public static int fieldOfView;
    // "Foliage Distance" Video option, 0 to 100: from 20% to 100% of Render Distance * chunk width, where Foliage stops being drawn (see FoliageRenderer.RefreshDistance)
    public static int foliageRenderDistance;
    // "Particles" Video option: whether the Particle Emitters (and the Anchors they listen to) run. Read when a game session starts (see ChunkLoader)
    public static bool particlesOn;
    // "Grass Shadows" Video option: whether Foliage (grass blades) casts shadows from the sun and moon. Read every frame by FoliageRenderer.Render
    public static bool grassShadowsOn;
    // "Language" option: code of the language the game is shown in (a folder of Resources/Localization, see Localization)
    public static string language = Localization.DEFAULT_LANGUAGE;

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
        Configurations.AddToDictEntry("subtitles", DATATYPE.BOOL, (Object)true);
        Configurations.AddToDictEntry("fov", DATATYPE.INT, (Object)60);
        Configurations.AddToDictEntry("foliage_render_distance", DATATYPE.INT, (Object)50);
        Configurations.AddToDictEntry("particles", DATATYPE.BOOL, (Object)true);
        Configurations.AddToDictEntry("grass_shadows", DATATYPE.BOOL, (Object)true);
        Configurations.AddToDictEntry("language", DATATYPE.STRING, (Object)Localization.DEFAULT_LANGUAGE);
        Configurations.firstRun = false;
    }


    public static void SetFoliageRenderDistance(int percentage){
        Configurations.foliageRenderDistance = Mathf.Clamp(percentage, 0, 100);
    }

    // Shows the game in a language. A code that isn't in LANGUAGE_LIST (a deleted language, a typo in config.cfg) becomes English.
    // Without the Loader (a scene opened directly in the Editor) no language is loaded, so the code is kept as it is
    public static void SetLanguage(string code){
        if(string.IsNullOrEmpty(code) || (Localization.IsLoaded() && !Localization.HasLanguage(code)))
            code = Localization.DEFAULT_LANGUAGE;

        Configurations.language = code;
        Localization.SetLanguage(code);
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
        }
        else{
            ParseConfigFile();
        }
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
        CreateBoolField("subtitles", subtitlesOn);
        CreateIntField("fov", fieldOfView);
        CreateIntField("foliage_render_distance", foliageRenderDistance);
        CreateBoolField("particles", particlesOn);
        CreateBoolField("grass_shadows", grassShadowsOn);
        CreateStringField("language", language);

        Configurations.file.Close();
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
