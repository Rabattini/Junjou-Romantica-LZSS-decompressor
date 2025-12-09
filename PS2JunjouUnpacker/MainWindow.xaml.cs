using PS2JunjouUnpacker.Core;
using PS2JunjouUnpacker.ViewModels;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Forms = System.Windows.Forms;

namespace PS2JunjouUnpacker
{
    public partial class MainWindow : Window
    {
        private string? _path;
        private byte[]? _blob;

        private readonly ObservableCollection<SignatureOption> _sigOptions = new();
        private readonly ObservableCollection<HitView> _hits = new();
        private readonly ObservableCollection<YklzEntryView> _entries = new();

        private List<Hit> _rawHits = new();
        private List<YklzEntry> _rawEntries = new();

        private bool _busy = false;

        public MainWindow()
        {
            InitializeComponent();

            foreach (var kv in Signatures.SignatureExts)
            {
                string name = Encoding.ASCII.GetString(kv.Key);
                bool enabled = Signatures.DefaultSigEnabled.TryGetValue(name, out var e) ? e : true;
                _sigOptions.Add(new SignatureOption(kv.Key, kv.Value, enabled));
            }

            SigItems.ItemsSource = _sigOptions;
            HitsGrid.ItemsSource = _hits;
            YklzGrid.ItemsSource = _entries;

            AppendSigLog("Ready.");
            AppendYklzLog("Ready.");
        }

        // -----------------------------
        // UI state helpers
        // -----------------------------
        private void SetBusy(bool busy)
        {
            _busy = busy;

            BtnOpenFile.IsEnabled = !busy;
            BtnScanSig.IsEnabled = !busy;
            BtnExtractSig.IsEnabled = !busy;

            BtnScanYklz.IsEnabled = !busy;
            BtnDecSelected.IsEnabled = !busy;
            BtnDecAll.IsEnabled = !busy;
            BtnDecSingleFile.IsEnabled = !busy;

            Tabs.IsEnabled = !busy;
        }

        private void SetStatus(string text) => TxtStatus.Text = text;

        private void StartIndeterminate(string text)
        {
            Progress.IsIndeterminate = true;
            Progress.Maximum = 100;
            Progress.Value = 0;
            SetStatus(text);
        }

        private void StartDeterminate(int total, string text)
        {
            Progress.IsIndeterminate = false;
            Progress.Maximum = Math.Max(1, total);
            Progress.Value = 0;
            SetStatus(text);
        }

        private void UpdateProgress(int current, int total, string? status = null)
        {
            Progress.IsIndeterminate = false;
            Progress.Maximum = Math.Max(1, total);
            Progress.Value = Math.Min(current, total);
            if (!string.IsNullOrEmpty(status))
                SetStatus(status);
        }

        private void StopProgress(string text)
        {
            Progress.IsIndeterminate = false;
            Progress.Maximum = 100;
            Progress.Value = 0;
            SetStatus(text);
        }

        private void AppendSigLog(string text)
        {
            SigLog.AppendText(text + Environment.NewLine);
            SigLog.ScrollToEnd();
        }

        private void AppendYklzLog(string text)
        {
            YklzLog.AppendText(text + Environment.NewLine);
            YklzLog.ScrollToEnd();
        }

        private List<byte[]> SelectedSignatures()
            => _sigOptions.Where(s => s.IsEnabled).Select(s => s.Signature).ToList();

        // -----------------------------
        // Open file
        // -----------------------------
        private void BtnOpenFile_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;

            var ofd = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Select file",
                Filter = "All files (*.*)|*.*"
            };

            if (ofd.ShowDialog() != true)
                return;

            try
            {
                _path = ofd.FileName;
                _blob = File.ReadAllBytes(_path);
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            _rawHits.Clear();
            _rawEntries.Clear();
            _hits.Clear();
            _entries.Clear();

            TxtFileInfo.Text = $"{System.IO.Path.GetFileName(_path)} ({_blob.Length} bytes)";

            SigLog.Clear();
            YklzLog.Clear();
            AppendSigLog($"Opened: {_path}");
            AppendYklzLog($"Opened: {_path}");

            SetStatus("File loaded.");
        }

        // -----------------------------
        // Scan signatures
        // -----------------------------
        private async void BtnScanSig_Click(object sender, RoutedEventArgs e)
        {
            if (_blob == null)
            {
                System.Windows.MessageBox.Show("Open a file first.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var sigs = SelectedSignatures();
            if (sigs.Count == 0)
            {
                System.Windows.MessageBox.Show("Select at least one signature.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            SetBusy(true);
            StartDeterminate(sigs.Count, "Scanning signatures...");

            _hits.Clear();
            _rawHits.Clear();

            try
            {
                var data = _blob;

                var hits = await Task.Run(() =>
                {
                    return CoreOps.FindSignatureHitsProgress(
                        data,
                        sigs,
                        (cur, tot) =>
                        {
                            Dispatcher.Invoke(() =>
                            {
                                UpdateProgress(cur, tot, $"Signatures: {cur}/{tot}");
                            });
                        }
                    );
                });

                _rawHits = hits;

                foreach (var h in hits)
                    _hits.Add(new HitView(h));

                AppendSigLog($"Found {hits.Count} hits.");
                if (hits.Count == 0)
                    AppendSigLog("Tip: there may be a custom index/table or pre-compressed data.");

                StopProgress("Signature scan complete.");
            }
            catch (Exception ex)
            {
                StopProgress("Error.");
                System.Windows.MessageBox.Show(ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        // -----------------------------
        // Extract by signatures
        // -----------------------------
        private async void BtnExtractSig_Click(object sender, RoutedEventArgs e)
        {
            if (_blob == null || string.IsNullOrEmpty(_path))
            {
                System.Windows.MessageBox.Show("Open a file first.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var sigs = SelectedSignatures();
            if (sigs.Count == 0 && _rawHits.Count == 0)
            {
                System.Windows.MessageBox.Show("Select at least one signature.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string? outDir = PickFolder("Select output folder");
            if (string.IsNullOrEmpty(outDir))
                return;

            SetBusy(true);

            try
            {
                var baseName = System.IO.Path.GetFileNameWithoutExtension(_path);
                var data = _blob;

                // capture UI flags on UI thread
                bool tryLzss = ChkTryLzssOnYklzSegments.IsChecked == true;

                if (_rawHits.Count == 0)
                {
                    StartDeterminate(sigs.Count, "Scanning signatures...");

                    var scanHits = await Task.Run(() =>
                    {
                        return CoreOps.FindSignatureHitsProgress(
                            data,
                            sigs,
                            (cur, tot) =>
                            {
                                Dispatcher.Invoke(() =>
                                {
                                    UpdateProgress(cur, tot, $"Signature scan: {cur}/{tot}");
                                });
                            }
                        );
                    });

                    _rawHits = scanHits;
                    _hits.Clear();
                    foreach (var h in scanHits)
                        _hits.Add(new HitView(h));

                    AppendSigLog($"Found {scanHits.Count} hits.");

                    if (scanHits.Count == 0)
                    {
                        StopProgress("No signatures found.");
                        return;
                    }
                }

                var uniqueOffsets = _rawHits.Select(h => h.Offset).Distinct().OrderBy(x => x).ToList();
                int totalSegments = Math.Max(1, uniqueOffsets.Count);
                StartDeterminate(totalSegments, "Extracting by signatures...");

                int segs = 0;
                int extras = 0;

                await Task.Run(() =>
                {
                    (segs, extras) = CoreOps.CarveByHits(
                        data,
                        _rawHits,
                        outDir!,
                        baseName,
                        Signatures.SignatureExts,
                        tryLzss,
                        (msg) => Dispatcher.Invoke(() => AppendSigLog(msg)),
                        (cur, tot) => Dispatcher.Invoke(() => UpdateProgress(cur, tot, $"Extracting: {cur}/{tot}"))
                    );
                });

                StopProgress("Signature extraction complete.");

                System.Windows.MessageBox.Show(
                    $"Segments extracted: {segs}\nExtra outputs (LZSS/YKLZ): {extras}\nOutput: {outDir}",
                    "Done",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information
                );
            }
            catch (Exception ex)
            {
                StopProgress("Error.");
                System.Windows.MessageBox.Show(ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        // -----------------------------
        // Scan YKLZ
        // -----------------------------
        private async void BtnScanYklz_Click(object sender, RoutedEventArgs e)
        {
            if (_blob == null)
            {
                System.Windows.MessageBox.Show("Open a file first.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            SetBusy(true);
            StartIndeterminate("Scanning YKLZ...");

            _entries.Clear();
            _rawEntries.Clear();

            try
            {
                var data = _blob;

                var entries = await Task.Run(() => CoreOps.ScanYklz(data));

                _rawEntries = entries;

                foreach (var en in entries)
                    _entries.Add(new YklzEntryView(en));

                AppendYklzLog($"Found {entries.Count} YKLZ entries.");

                StopProgress("YKLZ scan complete.");
            }
            catch (Exception ex)
            {
                StopProgress("Error.");
                System.Windows.MessageBox.Show(ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        // -----------------------------
        // Decompress selected
        // -----------------------------
        private async void BtnDecSelected_Click(object sender, RoutedEventArgs e)
        {
            if (_blob == null || _rawEntries.Count == 0)
            {
                System.Windows.MessageBox.Show("Run the YKLZ scan first.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var selected = YklzGrid.SelectedItems.Cast<YklzEntryView>().ToList();
            if (selected.Count == 0)
            {
                System.Windows.MessageBox.Show("Select one or more YKLZ entries.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string? outDir = PickFolder("Select output folder");
            if (string.IsNullOrEmpty(outDir))
                return;

            // capture UI flags on UI thread
            bool limitNext = ChkLimitNext.IsChecked == true;
            bool saveRaw = ChkSaveRaw.IsChecked == true;

            SetBusy(true);
            StartDeterminate(selected.Count, "Decompressing selected...");

            try
            {
                var baseName = System.IO.Path.GetFileNameWithoutExtension(_path ?? "file");
                var blob = _blob;
                int total = selected.Count;
                int ok = 0;

                await Task.Run(() =>
                {
                    for (int i = 0; i < total; i++)
                    {
                        var view = selected[i];
                        var eIdx = view.Index;
                        var entry = _rawEntries[eIdx];

                        try
                        {
                            WriteEntryWorker(blob, entry, outDir!, baseName, limitNext, saveRaw);
                            ok++;
                        }
                        catch (Exception ex)
                        {
                            Dispatcher.Invoke(() => AppendYklzLog($"ERROR {entry.Index} @ 0x{entry.Offset:X}: {ex.Message}"));
                        }

                        int cur = i + 1;
                        Dispatcher.Invoke(() => UpdateProgress(cur, total, $"Selected: {cur}/{total}"));
                    }
                });

                StopProgress("Selected decompression complete.");

                System.Windows.MessageBox.Show($"Decompressed {ok}/{total} selected entries.", "Done",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                StopProgress("Error.");
                System.Windows.MessageBox.Show(ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        // -----------------------------
        // Decompress all
        // -----------------------------
        private async void BtnDecAll_Click(object sender, RoutedEventArgs e)
        {
            if (_blob == null || _rawEntries.Count == 0)
            {
                System.Windows.MessageBox.Show("Run the YKLZ scan first.", "Info", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string? outDir = PickFolder("Select output folder");
            if (string.IsNullOrEmpty(outDir))
                return;

            // capture UI flags on UI thread
            bool limitNext = ChkLimitNext.IsChecked == true;
            bool saveRaw = ChkSaveRaw.IsChecked == true;

            SetBusy(true);
            StartDeterminate(Math.Max(1, _rawEntries.Count), "Decompressing all YKLZ...");

            try
            {
                var baseName = System.IO.Path.GetFileNameWithoutExtension(_path ?? "file");
                var blob = _blob;
                int total = _rawEntries.Count;
                int ok = 0;

                await Task.Run(() =>
                {
                    for (int i = 0; i < total; i++)
                    {
                        var entry = _rawEntries[i];

                        try
                        {
                            WriteEntryWorker(blob, entry, outDir!, baseName, limitNext, saveRaw);
                            ok++;
                        }
                        catch (Exception ex)
                        {
                            Dispatcher.Invoke(() => AppendYklzLog($"ERROR {entry.Index} @ 0x{entry.Offset:X}: {ex.Message}"));
                        }

                        int cur = i + 1;
                        Dispatcher.Invoke(() => UpdateProgress(cur, Math.Max(1, total), total == 0 ? "All: 0/0" : $"All: {cur}/{total}"));
                    }
                });

                StopProgress("Full decompression complete.");

                System.Windows.MessageBox.Show($"Decompressed {ok}/{total} entries.", "Done",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                StopProgress("Error.");
                System.Windows.MessageBox.Show(ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        // -----------------------------
        // Decompress single YKLZ file
        // -----------------------------
        private async void BtnDecSingleFile_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;

            var ofd = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Select a YKLZ file",
                Filter = "YKLZ (*.yklz;*.YKLZ)|*.yklz;*.YKLZ|All files (*.*)|*.*"
            };

            if (ofd.ShowDialog() != true)
                return;

            string? outDir = PickFolder("Select output folder");
            if (string.IsNullOrEmpty(outDir))
                return;

            SetBusy(true);
            StartIndeterminate("Decompressing single YKLZ...");

            try
            {
                string path = ofd.FileName;
                byte[] data = File.ReadAllBytes(path);
                string baseName = System.IO.Path.GetFileNameWithoutExtension(path);

                byte[] dec = await Task.Run(() => CoreOps.LzssDecompress(data));

                string outName = $"{baseName}.yklz.dec.bin";
                Directory.CreateDirectory(outDir!);
                File.WriteAllBytes(System.IO.Path.Combine(outDir!, outName), dec);

                AppendYklzLog($"Single YKLZ OK -> {outName} ({dec.Length} bytes)");

                StopProgress("Single-file decompression complete.");

                System.Windows.MessageBox.Show($"File saved:\n{System.IO.Path.Combine(outDir!, outName)}", "Done",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                StopProgress("Error.");
                System.Windows.MessageBox.Show($"Failed to decompress YKLZ:\n{ex.Message}", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        // -----------------------------
        // Worker-only helper
        // -----------------------------
        private void WriteEntryWorker(byte[] blob, YklzEntry e, string outDir, string baseName, bool limitNext, bool saveRaw)
        {
            byte[] chunk;
            if (limitNext && e.NextOffset is not null && e.NextOffset.Value > e.Offset)
                chunk = blob[e.Offset..e.NextOffset.Value];
            else
                chunk = blob[e.Offset..];

            if (saveRaw)
            {
                string rawName = $"{baseName}_YKLZ_{e.Index:0000}_off_{e.Offset:X8}_param{e.ParamByte:X2}_raw.bin";
                File.WriteAllBytes(Path.Combine(outDir, rawName), chunk);
                Dispatcher.Invoke(() => AppendYklzLog($"RAW {e.Index} -> {rawName} (chunk_len={chunk.Length})"));
            }

            byte[] dec = CoreOps.LzssDecompress(chunk);

            string name = $"{baseName}_YKLZ_{e.Index:0000}_off_{e.Offset:X8}_param{e.ParamByte:X2}_out{e.OutSize}.bin";
            File.WriteAllBytes(Path.Combine(outDir, name), dec);

            Dispatcher.Invoke(() => AppendYklzLog($"OK {e.Index} -> {name} (chunk_len={chunk.Length})"));
        }

        // -----------------------------
        // Folder picker (WinForms)
        // -----------------------------
        private static string? PickFolder(string description)
        {
            using var dlg = new Forms.FolderBrowserDialog
            {
                Description = description,
                UseDescriptionForTitle = true,
                ShowNewFolderButton = true
            };

            var result = dlg.ShowDialog();
            if (result == Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
                return dlg.SelectedPath;

            return null;
        }
    }
}
