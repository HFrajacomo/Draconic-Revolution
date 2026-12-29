using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

/*
Editor only. Replaces the old Build/fix_server.bat.
A Server build (scenes Loader and Server, in that order) comes out named after the product: "Draconic Revolution.exe", "Draconic Revolution_Data", ...
The client only starts Server\Server.exe (Redirector and LocalServerLauncher), so after such a build every top-level file and folder
of the output whose name holds the exe name gets it replaced by "Server". Client builds are never touched.
The scenes are recorded while they are processed, so the check sees what was really built, whatever started the build.
Build And Run will not find the old exe to start after the rename: the build itself is fine, and the client starts the server anyway
*/
public class ServerBuildRenamer : IPreprocessBuildWithReport, IProcessSceneWithReport, IPostprocessBuildWithReport{
	private static readonly string LOADER_SCENE = "Assets/Scenes/Loader.unity";
	private static readonly string SERVER_SCENE = "Assets/Scenes/Server.unity";
	private static readonly string SERVER_NAME = "Server";

	private static List<string> builtScenes = new List<string>();

	// Last, after every other post-processor
	public int callbackOrder { get { return int.MaxValue; } }


	public void OnPreprocessBuild(BuildReport report){
		builtScenes.Clear();
	}

	public void OnProcessScene(Scene scene, BuildReport report){
		// Null outside of player builds (entering play mode)
		if(report == null)
			return;

		builtScenes.Add(scene.path);
	}

	public void OnPostprocessBuild(BuildReport report){
		if(report.summary.platformGroup != BuildTargetGroup.Standalone)
			return;
		if(!IsServerBuild())
			return;

		string outputPath = report.summary.outputPath;
		string dir = Path.GetDirectoryName(outputPath);
		string oldName = Path.GetFileNameWithoutExtension(outputPath);

		if(oldName == SERVER_NAME || string.IsNullOrEmpty(oldName))
			return;

		if(new DirectoryInfo(dir).Name != SERVER_NAME)
			Debug.LogWarning($"ServerBuildRenamer: the Server build is in \"{dir}\", but the client only looks for a folder named \"{SERVER_NAME}\"");

		// Folders first, then files, like fix_server.bat
		foreach(string path in Directory.GetDirectories(dir)){
			RenameEntry(path, oldName, true);
		}
		foreach(string path in Directory.GetFiles(dir)){
			RenameEntry(path, oldName, false);
		}
	}

	// Also used by ServerBuildDebloater
	public static bool IsServerBuild(){
		List<string> scenes = builtScenes;

		// Fallback, in case no scene went through OnProcessScene
		if(scenes.Count == 0){
			scenes = new List<string>();

			foreach(EditorBuildSettingsScene buildScene in EditorBuildSettings.scenes){
				if(buildScene.enabled)
					scenes.Add(buildScene.path);
			}
		}

		return scenes.Count == 2 && scenes[0] == LOADER_SCENE && scenes[1] == SERVER_SCENE;
	}

	private static void RenameEntry(string path, string oldName, bool isDirectory){
		string name = Path.GetFileName(path);

		if(!name.Contains(oldName))
			return;

		string newPath = Path.Combine(Path.GetDirectoryName(path), name.Replace(oldName, SERVER_NAME));

		try{
			// Left over from an older Server build in the same folder
			if(isDirectory){
				if(Directory.Exists(newPath))
					Directory.Delete(newPath, true);

				Directory.Move(path, newPath);
			}
			else{
				if(File.Exists(newPath))
					File.Delete(newPath);

				File.Move(path, newPath);
			}

			Debug.Log($"ServerBuildRenamer: renamed \"{name}\" to \"{Path.GetFileName(newPath)}\"");
		}
		catch(Exception e){
			Debug.LogError($"ServerBuildRenamer: could not rename \"{path}\" to \"{newPath}\" (is an old Server still running?): {e.Message}");
		}
	}
}
