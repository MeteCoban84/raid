using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Il2CppToolkit.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Raid.Toolkit.Common.API;

namespace Raid.Toolkit.Extensibility.Host.Server;

public class RuntimeManagerServer : ApiServer<IRuntimeManager>, IRuntimeManager, IHostedService
{
	private class ProcessState
	{
		public int ProcessId { get; set; }
		public DateTime NextAttemptUtc { get; set; }
		[MemberNotNullWhen(true, nameof(Descriptor), nameof(RuntimeContext))]
		public bool IsInjected => RuntimeContext != null && Descriptor != null;
		public InjectedRuntimeDescriptor? Descriptor { get; set; }
		public Il2CsRuntimeContext? RuntimeContext { get; set; }
	}

	private readonly Dictionary<int, ProcessState> ProcessStates = new();
	private readonly Dictionary<string, InjectedRuntimeDescriptor> InjectedRuntimes = new();
	private readonly IServerApplication? ServerApplication;
	private CancellationTokenSource? WorkerCancellation;
	private Task? WorkerTask;

	public event EventHandler<RuntimeAddedEventArgs>? OnAdded;
	public event EventHandler<RuntimeRemovedEventArgs>? OnRemoved;

	public RuntimeManagerServer(IServiceProvider serviceProvider, ILogger<ApiServer<IRuntimeManager>> logger)
		: base(logger)
	{
		ServerApplication = serviceProvider.GetService<IServerApplication>();
	}

	public Task<InjectedRuntimeDescriptor[]> GetRuntimes()
	{
		return Task.FromResult(InjectedRuntimes.Values.ToArray());
	}

	public Task StartAsync(CancellationToken cancellationToken)
	{
		ServerApplication?.RegisterApiServer(this);
		WorkerCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		WorkerTask = ServiceWorker(WorkerCancellation.Token);
		return Task.CompletedTask;
	}

	private async Task ServiceWorker(CancellationToken cancellationToken)
	{
		while (!cancellationToken.IsCancellationRequested)
		{
			try
			{
				RefreshProcesses();
			}
			catch (Exception ex)
			{
				Logger.LogError(ex, "Failed while checking for Raid processes.");
			}

			try
			{
				await Task.Delay(500, cancellationToken);
			}
			catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
			{
				break;
			}
		}
	}

	private void RefreshProcesses()
	{
		Process[] processes = Process.GetProcessesByName(Constants.TargetProcessName);
		Dictionary<int, Process> processMap = processes.ToDictionary(proc => proc.Id);

		// Find ProcessStates which have IsInjected==true but are no longer in the current processes
		List<int> removedProcessIds = new();
		foreach (var processState in ProcessStates.Values)
		{
			if (!processMap.ContainsKey(processState.ProcessId))
			{
				removedProcessIds.Add(processState.ProcessId);
				if (processState.IsInjected)
				{
					InjectedRuntimes.Remove(processState.Descriptor.Id);
					OnRemoved?.Invoke(this, new(processState.Descriptor));
					processState.RuntimeContext.Dispose();
				}
			}
		}

		// Remove from ProcessStates
		foreach (var processId in removedProcessIds)
		{
			ProcessStates.Remove(processId);
		}

		foreach (Process process in processes)
		{
			if (!ProcessStates.TryGetValue(process.Id, out ProcessState? state))
			{
				state = new ProcessState
				{
					ProcessId = process.Id
				};
				ProcessStates.Add(process.Id, state);
			}
			if (state.IsInjected)
				continue;

			if (state.NextAttemptUtc > DateTime.UtcNow)
				continue;

			try
			{
				// V3 TODO: Generate a different ID than process Id?
				Il2CsRuntimeContext context = new(process);
				state.RuntimeContext = context;

				InjectedRuntimeDescriptor descriptor = new(process.Id.ToString(), process.Id);
				state.Descriptor = descriptor;

				InjectedRuntimes.Add(descriptor.Id, descriptor);
				OnAdded?.Invoke(this, new RuntimeAddedEventArgs(descriptor));
			}
			catch (Exception ex)
			{
				state.RuntimeContext?.Dispose();
				state.RuntimeContext = null;
				state.Descriptor = null;
				state.NextAttemptUtc = DateTime.UtcNow.AddSeconds(10);
				Logger.LogWarning(ex,
					"Could not connect to Raid process {ProcessId}. Another attempt will be made automatically.",
					process.Id);
			}
		}

		foreach (Process process in processes)
			process.Dispose();
	}

	public async Task StopAsync(CancellationToken cancellationToken)
	{
		WorkerCancellation?.Cancel();
		if (WorkerTask != null)
		{
			try
			{
				await WorkerTask;
			}
			catch (OperationCanceledException) { }
		}

		foreach (ProcessState state in ProcessStates.Values)
			state.RuntimeContext?.Dispose();
		ProcessStates.Clear();
		InjectedRuntimes.Clear();
		WorkerCancellation?.Dispose();
	}
}
