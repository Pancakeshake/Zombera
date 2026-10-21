using System;
using UnityEditor;
using UnityEditor.Compilation;

/// <summary>
/// Closes the bridge port when Unity is about to unload the script domain.
///
/// Scripts reload on every compile. A reload aborts the listening thread without running any managed
/// cleanup, and the TCP socket it owned stays bound inside the Unity process — unreachable, but still
/// holding port 5326. The next Start() then cannot bind (or, before this fix, bound silently and
/// served nothing at all).
///
/// Three triggers are registered on purpose, because only the compilation callback is guaranteed to
/// run for every reload: <see cref="CompilationPipeline.compilationStarted"/> fires when compilation
/// begins (seconds before the domain is unloaded), <see cref="AssemblyReloadEvents.beforeAssemblyReload"/>
/// covers editor-initiated reloads, and <see cref="AppDomain.DomainUnload"/> is the last net.
/// </summary>
public partial class MeshyBridgeWindow
{
	[InitializeOnLoadMethod]
	static void RegisterBridgeLifecycleHooks()
	{
		MeshyBridgeDiagnostics.LogInfo("lifecycle", "Registering domain-reload hooks");

		CompilationPipeline.compilationStarted -= OnBridgeCompilationStarted;
		CompilationPipeline.compilationStarted += OnBridgeCompilationStarted;

		AssemblyReloadEvents.beforeAssemblyReload -= ShutdownBridgeForReload;
		AssemblyReloadEvents.beforeAssemblyReload += ShutdownBridgeForReload;

		EditorApplication.quitting -= ShutdownBridgeForReload;
		EditorApplication.quitting += ShutdownBridgeForReload;

		AppDomain.CurrentDomain.DomainUnload -= OnBridgeDomainUnload;
		AppDomain.CurrentDomain.DomainUnload += OnBridgeDomainUnload;
	}

	static void OnBridgeCompilationStarted(object context)
	{
		MeshyBridgeDiagnostics.LogInfo("lifecycle", "Compilation started: releasing the bridge port");
		ShutdownBridgeForReload();
	}

	static void OnBridgeDomainUnload(object sender, EventArgs e)
	{
		ShutdownBridgeForReload();
	}

	static void ShutdownBridgeForReload()
	{
		try
		{
			if (transportServer == null) return;

			string state = transportServer.IsRunning ? "running" : "bound but not running";
			MeshyBridgeDiagnostics.LogInfo("lifecycle", "Closing the bridge port (" + state + ")");

			// Non-blocking: a reload must not wait on a client read, but the listener and every
			// in-flight socket are closed synchronously here, which is what frees the port.
			transportServer.Stop(false);
			MeshyBridgeDiagnostics.LogInfo("lifecycle", "Bridge port closed");

			transportServer = null;
			servicesInitialized = false;
		}
		catch (Exception e)
		{
			MeshyBridgeDiagnostics.LogWarning("lifecycle", "Bridge shutdown before reload failed: " + e.Message);
		}
	}
}
