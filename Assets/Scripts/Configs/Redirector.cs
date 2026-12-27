using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public class Redirector : MonoBehaviour
{
    private InfoClient socket;
    private static bool SERVER_STARTED = false;

    // Const Strings
    private string serverFile = "Server.exe";
    // The old launcher, only a fallback in builds. A const, so the Editor (where it is unused) gives no warning
    private const string INVIS_LAUNCHER = "invisLaunchHelper.bat";


    void Start()
    {
        // This scene has no camera. Without a listener, the sound of the button that led here would be cut
        this.gameObject.AddComponent<AudioListener>();

        System.GC.Collect();
        Resources.UnloadUnusedAssets();

        if(World.GetSceneFlag()){
            SceneManager.LoadScene("Menu");
        }
        else{
            TryStartServer();
            this.socket = new InfoClient();
        }
    }

    void Update(){
        // If should redirect from Game to Menu
        if(World.GetSceneFlag()){
            return;
        }

        if(this.socket.ended){
            SceneManager.LoadScene("Game");
        }
        if(this.socket.backToMenu){
            SceneManager.LoadScene("Menu");
        }

        this.socket.Update();
    }

    public static void SetServerClosure(){SERVER_STARTED = false;}

    private void TryStartServer(){
        if(SERVER_STARTED)
            return;

        // If game world is in client
        if(World.isClient){
            string serverPath = EnvironmentVariablesCentral.serverDir + serverFile;

            if(!File.Exists(serverPath)){
                DebugTool.Log("Server does not exist");
                Panic();
                return;
            }

            // Headless, so it doesn't create a second graphics device competing with the client for the GPU
            string arguments = "-batchmode -nographics -Local";
            if(!string.IsNullOrEmpty(World.worldName))
                arguments += " -World " + LocalServerLauncher.QuoteArg(World.worldName);

            // No window, so the game keeps its focus (see LocalServerLauncher)
            bool started = LocalServerLauncher.Launch(serverPath, arguments, EnvironmentVariablesCentral.serverDir);

            #if !UNITY_EDITOR
                // Safety net until the silent launch is confirmed in IL2CPP builds: the old launcher, which opens cmd and PowerShell windows
                if(!started){
                    Debug.LogWarning("Redirector: silent Server launch failed, falling back to " + INVIS_LAUNCHER);
                    EnvironmentVariablesCentral.WriteInvisLaunchScript(World.worldName);
                    Application.OpenURL(EnvironmentVariablesCentral.serverDir + INVIS_LAUNCHER);
                    started = true;
                }
            #endif

            if(!started){
                Panic();
                return;
            }

            World.SetConnectionIP(new IPAddress(new byte[4]{127, 0, 0, 1}));
            SERVER_STARTED = true;
        }

        // If game world is in server
        else{
            string[] segmentedIP = World.IP.Split('.');
            byte[] connectionIP = new byte[4];

            // If it's not a valid IPv4
            if(segmentedIP.Length != 4){
                Panic();
            }
            // Tailors the IP
            else{
                for(int i=0; i < 4; i++){
                    try{
                        connectionIP[i] = (byte)Convert.ToInt16(segmentedIP[i]);
                    }
                    catch(Exception e){
                        Debug.Log(e);
                        Panic();
                    }
                }

                World.SetConnectionIP(new IPAddress(connectionIP));
            }
        }
    }

    // Triggers hazard protection and sends user back to menu screen
    public void Panic(){
        Debug.Log("Panic");
        SceneManager.LoadScene("Menu");
    }
}
