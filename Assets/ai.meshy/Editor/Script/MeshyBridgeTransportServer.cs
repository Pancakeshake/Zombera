using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;

/// <summary>
/// Owns the TCP listener the Meshy web app talks to on port 5326.
///
/// Two failure modes were measured in this project, and this class exists to make both impossible:
///
///  1. A SILENT CONNECTION USED TO WEDGE THE BRIDGE. The old loop accepted one client and then
///     blocked inside an unbounded <c>stream.Read</c> on the accept thread — so a browser preconnect
///     (a connection that opens and sends nothing yet) parked the loop forever. Every later request
///     then sat in the kernel backlog, never accepted and never answered: the bridge still reported
///     "Listening on port 5326" and IsRunning = true while serving nothing at all. Clients are now
///     handled on the thread pool with a receive timeout, so accepting never waits on a client.
///
///  2. A DOMAIN RELOAD USED TO LEAK THE PORT. Reloading scripts aborts the server thread without
///     closing its socket, leaving port 5326 bound inside the Unity process with no managed handle
///     to it. The old code bound with SO_REUSEADDR, so the next Start() SUCCEEDED against that ghost
///     and the new listener never received a connection — traffic went to the orphan's backlog.
///     The bind is now exclusive (a stale port throws instead of silently succeeding), and
///     MeshyBridgeWindow.Lifecycle.cs closes the listener before every reload.
/// </summary>
internal sealed class MeshyBridgeTransportServer
{
	const int ListenPort = 5326;
	const int ClientTimeoutMilliseconds = 5000;
	const int StopJoinTimeoutMilliseconds = 2000;

	readonly Action<NetworkStream> requestHandler;
	readonly Action<bool> runningStateChanged;

	readonly object clientsLock = new();
	readonly HashSet<TcpClient> activeClients = new();

	Thread serverThread;
	TcpListener listener;
	volatile bool stopRequested;

	internal bool IsRunning { get; private set; }

	/// <summary>Set when the port could not be bound, with an actionable message for the window/console.</summary>
	internal string BindError { get; private set; }

	internal MeshyBridgeTransportServer(Action<NetworkStream> requestHandler, Action<bool> runningStateChanged)
	{
		this.requestHandler = requestHandler;
		this.runningStateChanged = runningStateChanged;
	}

	internal void Start()
	{
		if (IsRunning || serverThread is { IsAlive: true })
			return;

		stopRequested = false;
		BindError = null;
		serverThread = new Thread(RunServerLoop) { IsBackground = true, Name = "MeshyBridgeListener" };
		serverThread.Start();
	}

	internal void Stop(bool blocking)
	{
		stopRequested = true;

		try
		{
			listener?.Stop();
		}
		catch (Exception e)
		{
			MeshyBridgeDiagnostics.LogWarning("server", "Listener stop warning: " + e.Message);
		}

		// Close in-flight clients too: a request handler blocked in a read must not outlive the server
		// (and must not keep the port alive across a domain reload).
		CloseActiveClients();

		if (!blocking || serverThread == null) return;

		if (!serverThread.Join(StopJoinTimeoutMilliseconds))
			MeshyBridgeDiagnostics.LogWarning("server", "Server thread did not stop within " + StopJoinTimeoutMilliseconds + " ms");
	}

	void RunServerLoop()
	{
		try
		{
			TcpListener candidate = new(IPAddress.Any, ListenPort);
			// Exclusive: if a previous reload leaked the port, binding fails loudly instead of
			// silently taking a second bind that receives no traffic.
			candidate.Server.ExclusiveAddressUse = true;
			candidate.Start();
			listener = candidate;

			IsRunning = true;
			runningStateChanged?.Invoke(true);
			MeshyBridgeDiagnostics.LogInfo("server", "Listening on port " + ListenPort);

			while (!stopRequested)
			{
				TcpClient client = AcceptOne();
				if (client == null) break;

				TrackClient(client);
				MeshyBridgeDiagnostics.LogInfo("transport", "Accepted connection from " + DescribeEndpoint(client));

				// Never handle a client on the accept thread: one slow or silent peer must not stop
				// the listener from accepting the next request.
				ThreadPool.QueueUserWorkItem(_ => HandleClient(client));
			}
		}
		catch (SocketException e) when (e.SocketErrorCode == SocketError.AddressAlreadyInUse)
		{
			BindError = "Port " + ListenPort + " is held by a socket this process cannot reach. It is left behind either by a "
				+ "script reload or by an ungraceful editor restart, and it can outlive the process that created it — a dead PID "
				+ "in netstat still shows LISTENING. Try closing and reopening the Meshy Bridge window first; if the port is still "
				+ "held, restart the Editor; if it survives that too, reboot, because only the last handle holder can release it.";
			MeshyBridgeDiagnostics.LogError("server", BindError, e);
		}
		catch (SocketException e) when (stopRequested || e.SocketErrorCode == SocketError.Interrupted)
		{
			// Expected when the listener is stopped.
		}
		catch (ObjectDisposedException) when (stopRequested)
		{
			// Expected when the listener is disposed while stopping.
		}
		catch (Exception e)
		{
			MeshyBridgeDiagnostics.LogError("server", "Server run error", e);
		}
		finally
		{
			try
			{
				listener?.Stop();
			}
			catch (Exception e)
			{
				MeshyBridgeDiagnostics.LogWarning("server", "Listener shutdown warning: " + e.Message);
			}

			CloseActiveClients();
			IsRunning = false;
			runningStateChanged?.Invoke(false);
			MeshyBridgeDiagnostics.LogInfo("server", "Server stopped");
		}
	}

	TcpClient AcceptOne()
	{
		try
		{
			return listener.AcceptTcpClient();
		}
		catch (SocketException e) when (stopRequested || e.SocketErrorCode == SocketError.Interrupted)
		{
			return null;
		}
		catch (ObjectDisposedException) when (stopRequested)
		{
			return null;
		}
	}

	void HandleClient(TcpClient client)
	{
		try
		{
			using NetworkStream stream = client.GetStream();
			stream.ReadTimeout = ClientTimeoutMilliseconds;
			stream.WriteTimeout = ClientTimeoutMilliseconds;

			requestHandler?.Invoke(stream);
		}
		catch (Exception e)
		{
			MeshyBridgeDiagnostics.LogWarning("transport", "Client handling failed: " + e.Message);
		}
		finally
		{
			UntrackClient(client);

			try
			{
				client.Close();
			}
			catch (Exception e)
			{
				MeshyBridgeDiagnostics.LogWarning("transport", "Client close warning: " + e.Message);
			}
		}
	}

	void TrackClient(TcpClient client)
	{
		lock (clientsLock)
		{
			activeClients.Add(client);
		}
	}

	void UntrackClient(TcpClient client)
	{
		lock (clientsLock)
		{
			activeClients.Remove(client);
		}
	}

	void CloseActiveClients()
	{
		TcpClient[] snapshot;

		lock (clientsLock)
		{
			snapshot = new TcpClient[activeClients.Count];
			activeClients.CopyTo(snapshot);
			activeClients.Clear();
		}

		foreach (TcpClient client in snapshot)
		{
			try
			{
				client.Close();
			}
			catch (Exception e)
			{
				MeshyBridgeDiagnostics.LogWarning("transport", "Client shutdown warning: " + e.Message);
			}
		}
	}

	static string DescribeEndpoint(TcpClient client)
	{
		try
		{
			return client.Client.RemoteEndPoint?.ToString() ?? "unknown";
		}
		catch (Exception)
		{
			return "unknown";
		}
	}
}
