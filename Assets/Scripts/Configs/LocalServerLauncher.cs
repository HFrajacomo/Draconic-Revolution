using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

using Debug = UnityEngine.Debug;

/*
Starts the local singleplayer Server (Server.exe) with no window at all, so the game never loses focus.
Server.exe is a Dedicated Server build: a console-subsystem exe, which Windows would give a console window.

On Windows it calls kernel32's CreateProcessW with CREATE_NO_WINDOW: the Server still gets a console (its stdout works), but the console has no window.
System.Diagnostics.Process is not used: IL2CPP builds did not support it (commit e7d3aae6), which is why builds used to open
invisLaunchHelper.bat (a cmd window, then a PowerShell window). A DllImport is not that API: IL2CPP compiles it into a direct native call.
Only IL2CPP-safe marshaling is used here: blittable structs, IntPtr handles, int instead of bool, a StringBuilder and Unicode strings, no callbacks.

The process handles are closed right away: the local Server quits by itself when its Client disconnects (Server.cs), so nobody has to track it.
*/
public static class LocalServerLauncher{
	#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
	// The new console process gets a console with no window
	private const uint CREATE_NO_WINDOW = 0x08000000;

	// Win32 STARTUPINFOW. Only cb is filled: no flags, so no window or handle settings are passed
	[StructLayout(LayoutKind.Sequential)]
	private struct STARTUPINFOW{
		public int cb;
		public IntPtr lpReserved;
		public IntPtr lpDesktop;
		public IntPtr lpTitle;
		public uint dwX;
		public uint dwY;
		public uint dwXSize;
		public uint dwYSize;
		public uint dwXCountChars;
		public uint dwYCountChars;
		public uint dwFillAttribute;
		public uint dwFlags;
		public ushort wShowWindow;
		public ushort cbReserved2;
		public IntPtr lpReserved2;
		public IntPtr hStdInput;
		public IntPtr hStdOutput;
		public IntPtr hStdError;
	}

	// Win32 PROCESS_INFORMATION
	[StructLayout(LayoutKind.Sequential)]
	private struct PROCESS_INFORMATION{
		public IntPtr hProcess;
		public IntPtr hThread;
		public uint dwProcessId;
		public uint dwThreadId;
	}

	// lpCommandLine must be a writable buffer: CreateProcessW may change it, so it is a StringBuilder
	[DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern int CreateProcessW(string lpApplicationName, StringBuilder lpCommandLine, IntPtr lpProcessAttributes, IntPtr lpThreadAttributes,
		int bInheritHandles, uint dwCreationFlags, IntPtr lpEnvironment, string lpCurrentDirectory, ref STARTUPINFOW lpStartupInfo, out PROCESS_INFORMATION lpProcessInformation);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern int CloseHandle(IntPtr hObject);
	#endif


	// Starts exePath with the given arguments in workingDir, with no window. Returns false (and logs why) when it could not be started
	public static bool Launch(string exePath, string arguments, string workingDir){
		#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
			try{
				// argv[0] is the quoted exe path, like a shell would pass it
				StringBuilder commandLine = new StringBuilder($"\"{exePath}\" {arguments}");
				STARTUPINFOW startupInfo = new STARTUPINFOW();
				startupInfo.cb = Marshal.SizeOf(typeof(STARTUPINFOW));
				PROCESS_INFORMATION processInfo;

				if(CreateProcessW(exePath, commandLine, IntPtr.Zero, IntPtr.Zero, 0, CREATE_NO_WINDOW, IntPtr.Zero, workingDir, ref startupInfo, out processInfo) == 0){
					Debug.LogError($"LocalServerLauncher: CreateProcessW failed for \"{exePath}\" with Win32 error {Marshal.GetLastWin32Error()}");
					return false;
				}

				CloseHandle(processInfo.hThread);
				CloseHandle(processInfo.hProcess);
				return true;
			}
			// Only if the native call itself could not be made (missing dll/entry point or unsupported marshaling in this backend)
			catch(Exception e){
				Debug.LogError($"LocalServerLauncher: could not call CreateProcessW: {e.GetType().Name}: {e.Message}");
				return false;
			}
		#else
			try{
				Process process = new Process();
				process.StartInfo.FileName = exePath;
				process.StartInfo.Arguments = arguments;
				process.StartInfo.WorkingDirectory = workingDir;
				process.StartInfo.UseShellExecute = false;
				process.StartInfo.CreateNoWindow = true;

				bool started = process.Start();
				process.Dispose();
				return started;
			}
			catch(Exception e){
				Debug.LogError($"LocalServerLauncher: could not start \"{exePath}\": {e.GetType().Name}: {e.Message}");
				return false;
			}
		#endif
	}

	// Quotes one argument for the Windows command line, so names with spaces stay one argument.
	// A quote inside, or a backslash at the end (it would escape the closing quote), cannot be passed safely, so they are removed
	public static string QuoteArg(string arg){
		return "\"" + arg.Replace("\"", "").TrimEnd('\\') + "\"";
	}
}
