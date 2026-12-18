using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using OrionCE.Bridge;
using OrionCE.Services;

namespace OrionCE.Views
{
    public sealed class TaskRow
    {
        public int Pid { get; init; }
        public string TaskName { get; init; } = string.Empty;
        public string Category { get; init; } = "tab";
        public long PrivateBytes { get; init; }
        public double MemMb => PrivateBytes / 1048576.0;
        public string MemLabel => $"{MemMb:N1} MB";
        public double CpuPct { get; init; }
        public string CpuLabel => CpuPct >= 0.05 ? $"{CpuPct:F1} %" : "0.0 %";
        public int Handles { get; init; }
        public bool IsMain { get; init; }
    }

    public partial class TaskMgrWin : Window
    {
        [DllImport("psapi.dll", SetLastError = true)]
        private static extern bool EmptyWorkingSet(IntPtr hProcess);

        private readonly TabSvc tabSvc;
        private readonly DispatcherTimer timer;
        private readonly Dictionary<int, (TimeSpan Cpu, DateTime At)> prevCpu = new();
        private List<TaskRow> allRows = new();
        private string sortCol = "Memoria (MB)";
        private bool sortDesc = true;
        private bool isBusy;
        private bool isClosed;

        public TaskMgrWin(TabSvc tabs)
        {
            InitializeComponent();
            tabSvc = tabs;
            timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
            timer.Tick += (_, _) => _ = RefreshTasksAsync();
            Loaded += (_, _) =>
            {
                _ = RefreshTasksAsync();
                timer.Start();
            };
            Closed += (_, _) =>
            {
                isClosed = true;
                timer.Stop();
            };
        }

        private async System.Threading.Tasks.Task RefreshTasksAsync()
        {
            if (isBusy || isClosed) return;
            isBusy = true;
            try
            {
                // SNAPSHOT TAB-TO-PID MAP ON UI THREAD ONLY (FAST, NO OS PROCESS ENUMERATION)
                var pidToTabs = new Dictionary<int, List<string>>();
                foreach (var tab in tabSvc.Tabs)
                {
                    if (tab.Host == null || tab.Host.Hwnd == IntPtr.Zero) continue;
                    using var lease = new PageLease(tab.Host.Hwnd);
                    int pid = lease.Pid;
                    if (pid <= 0) continue;
                    string label = string.IsNullOrWhiteSpace(tab.Title) ? tab.DomainText : tab.Title;
                    if (!pidToTabs.TryGetValue(pid, out var list))
                    {
                        list = new List<string>();
                        pidToTabs[pid] = list;
                    }
                    list.Add(label);
                }

                int rootPid = Environment.ProcessId;
                int cpuCount = Math.Max(1, Environment.ProcessorCount);
                var prevSnapshot = new Dictionary<int, (TimeSpan Cpu, DateTime At)>(prevCpu);

                // SCAN ALL OS PROCESSES AND MEMORY COUNTERS OFF THE UI THREAD
                var (rows, nextCpu) = await System.Threading.Tasks.Task.Run(() =>
                {
                    DateTime now = DateTime.UtcNow;
                    var result = new List<TaskRow>();
                    var updatedCpu = new Dictionary<int, (TimeSpan Cpu, DateTime At)>();
                    var memSnap = SessionMemory.Read();

                    foreach (var proc in Process.GetProcesses())
                    {
                        using (proc)
                        {
                            bool isRoot = proc.Id == rootPid;
                            long? privBytes = memSnap.ForPage(proc.Id);
                            if (!isRoot && !privBytes.HasValue) continue;

                            double cpuPct = 0.0;
                            int handles = 0;
                            string roleName;
                            string cat;
                            try
                            {
                                handles = proc.HandleCount;
                                TimeSpan curCpu = proc.TotalProcessorTime;
                                if (prevSnapshot.TryGetValue(proc.Id, out var prev))
                                {
                                    double wallMs = (now - prev.At).TotalMilliseconds;
                                    if (wallMs > 100)
                                        cpuPct = Math.Clamp((curCpu - prev.Cpu).TotalMilliseconds / (wallMs * cpuCount) * 100.0, 0.0, 100.0);
                                }
                                updatedCpu[proc.Id] = (curCpu, now);

                                if (isRoot)
                                {
                                    roleName = "Navegador: OrionCE (Principal)";
                                    cat = "browser";
                                }
                                else if (string.Equals(proc.ProcessName, "WebKitNetworkProcess", StringComparison.OrdinalIgnoreCase))
                                {
                                    roleName = "Red: WebKitNetworkProcess (cURL / Rust AdBlock)";
                                    cat = "browser";
                                }
                                else if (string.Equals(proc.ProcessName, "WebKitGPUProcess", StringComparison.OrdinalIgnoreCase))
                                {
                                    roleName = "GPU: WebKitGPUProcess";
                                    cat = "browser";
                                }
                                else if (pidToTabs.TryGetValue(proc.Id, out var titles) && titles.Count > 0)
                                {
                                    roleName = titles.Count == 1
                                        ? $"Pestaña: {titles[0]}"
                                        : $"Pestañas ({titles.Count}): {string.Join(" · ", titles.Take(2))}";
                                    cat = "tab";
                                }
                                else
                                {
                                    roleName = $"Proceso WebKit ({proc.ProcessName})";
                                    cat = "browser";
                                }
                            }
                            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or ArgumentException)
                            {
                                continue;
                            }

                            result.Add(new TaskRow
                            {
                                Pid = proc.Id,
                                TaskName = roleName,
                                Category = cat,
                                PrivateBytes = privBytes ?? 0,
                                CpuPct = cpuPct,
                                Handles = handles,
                                IsMain = isRoot
                            });
                        }
                    }
                    return (result, updatedCpu);
                });

                if (isClosed) return;
                prevCpu.Clear();
                foreach (var kv in nextCpu) prevCpu[kv.Key] = kv.Value;
                allRows = rows;
                ApplyFilterAndSort();
            }
            finally
            {
                isBusy = false;
            }
        }

        private void ApplyFilterAndSort()
        {
            if (TaskList == null || SummaryTxt == null) return;
            int? selectedPid = (TaskList.SelectedItem as TaskRow)?.Pid;
            string mode = TabTabsBtn?.IsChecked == true ? "tab"
                : TabBrowserBtn?.IsChecked == true ? "browser" : "all";
            string query = (SearchBox?.Text ?? string.Empty).Trim();

            IEnumerable<TaskRow> q = allRows;
            if (mode != "all") q = q.Where(r => r.Category == mode);
            if (!string.IsNullOrEmpty(query))
            {
                q = q.Where(r => r.TaskName.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || r.Pid.ToString().Contains(query, StringComparison.OrdinalIgnoreCase));
            }

            q = sortCol switch
            {
                "Tarea" => sortDesc ? q.OrderByDescending(r => r.TaskName) : q.OrderBy(r => r.TaskName),
                "CPU" => sortDesc ? q.OrderByDescending(r => r.CpuPct) : q.OrderBy(r => r.CpuPct),
                "Handles" => sortDesc ? q.OrderByDescending(r => r.Handles) : q.OrderBy(r => r.Handles),
                "PID" => sortDesc ? q.OrderByDescending(r => r.Pid) : q.OrderBy(r => r.Pid),
                _ => sortDesc ? q.OrderByDescending(r => r.PrivateBytes) : q.OrderBy(r => r.PrivateBytes)
            };

            var list = q.ToList();
            TaskList.ItemsSource = list;
            if (selectedPid.HasValue)
                TaskList.SelectedItem = list.FirstOrDefault(r => r.Pid == selectedPid.Value);

            double totalMb = allRows.Sum(r => r.MemMb);
            double totalCpu = allRows.Sum(r => r.CpuPct);
            SummaryTxt.Text = $"RAM privada total: {totalMb:N1} MB  ·  Procesos: {allRows.Count}  ·  CPU: {totalCpu:F1} %";
        }

        private void OnFilterChanged(object sender, RoutedEventArgs e) => ApplyFilterAndSort();
        private void OnSearchChanged(object sender, TextChangedEventArgs e) => ApplyFilterAndSort();

        private void OnColumnHeaderClick(object sender, RoutedEventArgs e)
        {
            if (e.OriginalSource is not GridViewColumnHeader hdr || hdr.Column == null) return;
            string col = hdr.Column.Header?.ToString() ?? string.Empty;
            if (string.IsNullOrEmpty(col)) return;
            if (sortCol == col) sortDesc = !sortDesc;
            else { sortCol = col; sortDesc = col != "Tarea"; }
            ApplyFilterAndSort();
        }

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            EndBtn.IsEnabled = TaskList.SelectedItem is TaskRow row && !row.IsMain;
        }

        private void OnEndTaskClick(object sender, RoutedEventArgs e)
        {
            if (TaskList.SelectedItem is not TaskRow row || row.IsMain) return;
            try
            {
                using var proc = Process.GetProcessById(row.Pid);
                proc.Kill(entireProcessTree: false);
                _ = RefreshTasksAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"No se pudo finalizar el proceso {row.Pid}: {ex.Message}", "Administrador de tareas", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void OnTrimClick(object sender, RoutedEventArgs e)
        {
            int trimmed = 0;
            foreach (var row in allRows)
            {
                try
                {
                    using var proc = Process.GetProcessById(row.Pid);
                    if (EmptyWorkingSet(proc.Handle)) trimmed++;
                }
                catch
                {
                    // IGNORE PROTECTED OR EXITED PROCESSES
                }
            }
            GC.Collect(2, GCCollectionMode.Aggressive, true, true);
            GC.WaitForPendingFinalizers();
            SummaryTxt.Text = $"Memoria compactada en {trimmed} procesos…";
            _ = RefreshTasksAsync();
        }
    }
}
