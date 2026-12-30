using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/*
Editor only. Removes from a finished Server build the files that only a client uses. The project's own files and Client builds are never touched.
To remove something else, add its path to UNUSED_PATHS. Only add what the Server can start and run without: UnityPlayer.dll needs dstorage.dll
to start, for example, even though the Server never draws anything
*/
public class ServerBuildDebloater : IPostprocessBuildWithReport{
	// Stands for the name of the exe, which is also in the name of the _Data folder
	private static readonly string EXE_NAME = "{exe}";

	// Files or folders, starting from the folder of the exe
	private static readonly string[] UNUSED_PATHS = {
		EXE_NAME + "_Data/StreamingAssets/Audio",	// AudioLoader loads nothing on the Server
		"D3D12"										// DirectX 12, only loaded to draw. The Server runs with -nographics
	};

	// Right before ServerBuildRenamer, which renames the _Data folder
	public int callbackOrder { get { return int.MaxValue - 1; } }


	public void OnPostprocessBuild(BuildReport report){
		if(report.summary.platformGroup != BuildTargetGroup.Standalone)
			return;
		if(!ServerBuildRenamer.IsServerBuild())
			return;

		string outputPath = report.summary.outputPath;
		string dir = Path.GetDirectoryName(outputPath);
		string exeName = Path.GetFileNameWithoutExtension(outputPath);
		long freed = 0;

		if(string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(exeName))
			return;

		foreach(string unusedPath in UNUSED_PATHS){
			freed += Remove(dir, unusedPath.Replace(EXE_NAME, exeName));
		}

		Debug.Log($"ServerBuildDebloater: the Server build is {ToMegabytes(freed)} MB smaller");
	}

	// Returns how many bytes were freed
	private static long Remove(string dir, string relativePath){
		string path = Path.Combine(dir, relativePath);
		long size;

		try{
			if(Directory.Exists(path)){
				size = GetFolderSize(path);
				Directory.Delete(path, true);
			}
			else if(File.Exists(path)){
				size = new FileInfo(path).Length;
				File.Delete(path);
			}
			else{
				Debug.LogWarning($"ServerBuildDebloater: \"{relativePath}\" isn't in the Server build. If Unity no longer puts it there, take it off UNUSED_PATHS");
				return 0;
			}
		}
		catch(Exception e){
			Debug.LogError($"ServerBuildDebloater: could not remove \"{path}\" (is an old Server still running?): {e.Message}");
			return 0;
		}

		Debug.Log($"ServerBuildDebloater: removed \"{relativePath}\" ({ToMegabytes(size)} MB)");
		return size;
	}

	private static long GetFolderSize(string path){
		long size = 0;

		foreach(string file in Directory.GetFiles(path, "*", SearchOption.AllDirectories)){
			size += new FileInfo(file).Length;
		}

		return size;
	}

	private static string ToMegabytes(long bytes){
		return (bytes / 1000000f).ToString("0.0");
	}
}
