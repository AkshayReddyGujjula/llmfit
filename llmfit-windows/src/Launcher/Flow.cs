using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace AppLauncher
{
    internal enum Step { Checking, Unpacking, Testing, Ready }

    /// <summary>A problem to show: which texts (error.[Kind].title and .text) and the technical reason.</summary>
    internal sealed class Problem
    {
        public string Kind, Title, Text, Details;
        public int ExitCode;
        /// <summary>The app is still starting: "Try again" becomes "Keep waiting".</summary>
        public bool StillStarting;
    }

    /// <summary>The whole job, on its own thread: look, unpack if needed, check, start the app, wait for its window. The
    /// loading window only reads the state below and calls Retry or Cancel.</summary>
    internal sealed class Flow
    {
        // The launcher's own exit codes, apart from the app's.
        public const int ExitDamaged = 100, ExitSpace = 101, ExitFolder = 102, ExitInUse = 103, ExitCheck = 104,
            ExitStart = 105, ExitOther = 106, ExitCancelled = 107;

        /// <summary>How the launcher tells the app where the user's exe is, and which event to set when its window shows.
        /// Passed in the environment, not on the command line: nothing to quote (a drive root ends in a backslash), and
        /// the app's arguments stay exactly as typed.</summary>
        public const string HomeVariable = "APP_LAUNCHER_HOME", ReadyVariable = "APP_LAUNCHER_READY";

        private readonly string _exe, _home, _productFolder, _arguments;
        private readonly bool _silent;
        private readonly AutoResetEvent _retry = new AutoResetEvent(false);
        private readonly ManualResetEvent _cancelled = new ManualResetEvent(false);
        private Installer _installer;
        private Process _app;
        private bool _readAll; // the app did not start last time: read every file before the next try
        private bool _filesGood; // this launcher read or wrote every file already: a next try runs only the checks
        private EventWaitHandle _ready, _failed;

        /// <summary>Set when there is something to show at once: a first unpack, or a problem.</summary>
        public readonly ManualResetEvent NeedWindow = new ManualResetEvent(false);
        public readonly ManualResetEvent Finished = new ManualResetEvent(false);

        // Read by the window.
        private long _done, _total;
        public volatile Step Step = Step.Checking;
        public volatile bool FirstTime, Full;
        public volatile Problem Problem;
        public volatile int ExitCode;
        public long Done => Interlocked.Read(ref _done);
        public long Total => Interlocked.Read(ref _total);
        public bool AppSignalled { get; private set; }

        /// <param name="silent">No window, ever: wait for the app and pass on its exit code.</param>
        public Flow(string exe, string home, string productFolder, string arguments, bool silent)
        {
            _exe = exe; _home = home; _productFolder = productFolder; _arguments = arguments; _silent = silent;
        }

        public void Begin(Step step, long total)
        {
            Interlocked.Exchange(ref _done, 0);
            Interlocked.Exchange(ref _total, total);
            Step = step;
        }

        public void Advance(long bytes) => Interlocked.Add(ref _done, bytes);

        public void ThrowIfCancelled() { if (_cancelled.WaitOne(0)) throw new OperationCanceledException(); }

        public void Cancel() => _cancelled.Set();

        public void Retry() { Problem = null; _retry.Set(); }

        public void Run()
        {
            try
            {
                while (true)
                {
                    Problem p;
                    try
                    {
                        if (_app == null) { if (!Prepare()) return; StartApp(); }
                        p = WaitForWindow();
                        if (p == null) return;
                    }
                    catch (OperationCanceledException) { ExitCode = ExitCancelled; Log.Write("Stopped by the user."); return; }
                    catch (Exception e) { p = Explain(e); }
                    ExitCode = p.ExitCode;
                    Log.Write("Problem (" + p.Kind + "): " + p.Details);
                    if (_silent)
                    {
                        try { Console.Error.WriteLine(p.Title + ". " + p.Text + " " + p.Details); } catch (IOException) { }
                        return;
                    }
                    Problem = p;
                    NeedWindow.Set();
                    if (p.StillStarting) { if (!WaitMore()) return; }
                    else if (WaitHandle.WaitAny(new WaitHandle[] { _retry, _cancelled }) == 1)
                    {
                        if (_readAll) _installer?.Distrust(); // the app did not start: the next start reads every file
                        return;
                    }
                    ExitCode = 0;
                    Log.Write(p.StillStarting ? "Waiting longer." : "Trying again.");
                }
            }
            finally { Finished.Set(); }
        }

        /// <summary>While "This is taking longer than usual" shows: the user may press a button, or the app may open or
        /// end by itself, and then the message goes away. False when the user closed the loading window.</summary>
        private bool WaitMore()
        {
            using (var ended = new ManualResetEvent(false))
            {
                ended.SafeWaitHandle = new Microsoft.Win32.SafeHandles.SafeWaitHandle(_app.Handle, false);
                if (WaitHandle.WaitAny(new WaitHandle[] { _retry, _cancelled, _ready, _failed, ended }) == 1) return false;
            }
            Problem = null;
            return true;
        }

        // ---- Make the unpacked app ready ----

        /// <summary>False when another launcher window took over.</summary>
        private bool Prepare()
        {
            Step = Step.Checking;
            var payload = Payload.Open(_exe);
            _installer = new Installer(payload, _productFolder, this);
            var state = Look();
            if (state == InstallState.Ready) return true;

            using (var one = OneAtATime.TryEnter())
            {
                if (!one.Entered)
                {
                    // Another start is already unpacking: show that one. A silent one has no window, so wait for it.
                    if (!_silent && OneAtATime.ShowOther(TimeSpan.FromSeconds(2))) { Log.Write("Already being made ready; showed that window."); return false; }
                    Full = true;
                    NeedWindow.Set();
                    one.Wait(_cancelled);
                    ThrowIfCancelled();
                }
                state = Look(); // the other one may have finished the work
                if (state == InstallState.Ready) return true;
                FirstTime = state == InstallState.Missing;
                Full = state != InstallState.CheckOnce; // the one-time check shows only when it is slow
                if (Full) NeedWindow.Set();

                var watch = Stopwatch.StartNew();
                Log.Write("Making version " + Config.Version + " ready (" + state + ") in " + _installer.Folder);
                _installer.DeleteLeftovers();
                var bad = 0;
                if (state == InstallState.Missing) _installer.Unpack();
                else if (!_filesGood || _installer.AnyWrongSize()) bad = _installer.Repair();
                else Log.Write("The files were good a moment ago: only the checks run again.");
                _filesGood = true;
                Log.Write("Files ready after " + watch.ElapsedMilliseconds + " ms.");
                if (state != InstallState.CheckOnce || bad > 0 || _readAll) RunChecks();
                _installer.WriteMarker(settled: state == InstallState.CheckOnce && bad == 0);
                _readAll = false;
                Log.Write("Everything is ready after " + watch.ElapsedMilliseconds + " ms.");
            }
            return true;
        }

        private InstallState Look()
        {
            var state = _installer.Look();
            return state == InstallState.Ready && _readAll ? InstallState.CheckOnce : state;
        }

        private sealed class CheckFailedException : Exception { public CheckFailedException(string m) : base(m) { } }

        /// <summary>Runs each [checkN] program of the config from the unpacked folder and reads its answer.</summary>
        private void RunChecks()
        {
            Begin(Step.Testing, 0);
            for (var i = 1; Config.Get("check" + i + ".file", null) is string relative; i++)
            {
                ThrowIfCancelled();
                var c = "check" + i;
                var file = Path.Combine(_installer.Folder, relative);
                var limit = Config.Number(c + ".timeout", 60) * 1000;
                var output = new StringBuilder();
                using (var p = new Process())
                {
                    p.StartInfo = new ProcessStartInfo(file, Config.Get(c + ".args", ""))
                    {
                        UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                        RedirectStandardInput = true, WorkingDirectory = Path.GetDirectoryName(file), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                    };
                    p.OutputDataReceived += (_, e) => { lock (output) output.Append(e.Data).Append(' '); };
                    p.ErrorDataReceived += (_, e) => { lock (output) output.Append(e.Data).Append(' '); }; // some programs answer here
                    var watch = Stopwatch.StartNew();
                    try { p.Start(); }
                    catch (Win32Exception e) { throw new CheckFailedException(relative + ": " + e.Message); }
                    p.StandardInput.Close();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    while (!p.WaitForExit(50))
                    {
                        if (watch.ElapsedMilliseconds < limit && !_cancelled.WaitOne(0)) continue;
                        try { p.Kill(); } catch (Exception e) when (e is InvalidOperationException || e is Win32Exception) { }
                        ThrowIfCancelled();
                        throw new CheckFailedException(relative + " gave no answer in " + limit / 1000 + " seconds.");
                    }
                    p.WaitForExit(); // all output read
                    string said;
                    lock (output) said = string.Join(" ", output.ToString().Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
                    var want = Config.Get(c + ".expect", "");
                    if (p.ExitCode != 0 || !(" " + said + " ").Contains(" " + want + " "))
                        throw new CheckFailedException(relative + " answered \"" + (said.Length > 120 ? said.Substring(0, 120) : said)
                            + "\" (code " + p.ExitCode + "), not \"" + want + "\".");
                    Log.Write(relative + " answered \"" + said + "\" after " + watch.ElapsedMilliseconds + " ms.");
                }
            }
        }

        // ---- Start the app ----

        private void StartApp()
        {
            Begin(Step.Ready, 0);
            ThrowIfCancelled();
            var name = @"Local\" + Config.Key + ".WindowShown." + Guid.NewGuid().ToString("N");
            _ready?.Dispose();
            _failed?.Dispose();
            _ready = new EventWaitHandle(false, EventResetMode.ManualReset, name);
            // Set by an app that cannot start and shows a message of its own: then we need not show another one.
            _failed = new EventWaitHandle(false, EventResetMode.ManualReset, name + ".Failed");
            // The current folder is left as it is, so a relative path in the arguments still works.
            var info = new ProcessStartInfo(Path.Combine(_installer.Folder, Config.AppExe), _arguments) { UseShellExecute = false };
            info.EnvironmentVariables[HomeVariable] = _home;
            info.EnvironmentVariables[ReadyVariable] = name;
            _app = Process.Start(info);
            // The user's double-click gave us the right to come to the front. Pass it on, so the app (or the copy of it
            // that is already open) can do so.
            if (!_silent) Native.AllowSetForegroundWindow(_app.Id);
            Log.Write("App started (process " + _app.Id + "), data folder offered: " + _home);
        }

        /// <summary>Null when all is well: the app's window shows, or the app handed over to a copy that is already open,
        /// or (silent) the app ended and its exit code is passed on.</summary>
        private Problem WaitForWindow()
        {
            using (var ended = new ManualResetEvent(false))
            {
                ended.SafeWaitHandle = new Microsoft.Win32.SafeHandles.SafeWaitHandle(_app.Handle, false);
                if (_silent)
                {
                    ended.WaitOne();
                    ExitCode = _app.ExitCode;
                    AppSignalled = _ready.WaitOne(0);
                    return null;
                }
                var seconds = Config.Number("start.timeout", 60);
                switch (WaitHandle.WaitAny(new WaitHandle[] { _ready, _failed, ended, _cancelled }, seconds * 1000)) // the app's own word comes before its end
                {
                    case 0:
                        AppSignalled = true;
                        Log.Write("The app's window is showing.");
                        return null;
                    case 1:
                        ExitCode = ExitStart;
                        Log.Write("The app could not start and says so itself.");
                        _installer.Distrust(); // a changed file may be the cause: the next start reads them all
                        return null;
                    case 2:
                        var code = _app.ExitCode;
                        _app.Dispose();
                        _app = null;
                        // 0 without a window of its own: it brought the copy that is already open to the front. When that
                        // copy is another version, say so: the user expects this one.
                        if (code == 0 && !_ready.WaitOne(0) && _installer.OtherVersionRuns())
                            return Make("older", ExitInUse, "Another version of the app is open.");
                        if (code == 0 || _ready.WaitOne(0)) { ExitCode = code; Log.Write("The app ended with code " + code + "."); return null; }
                        _readAll = true;
                        _filesGood = false;
                        return Make("start", ExitStart, "The app ended with code " + code + " (0x" + code.ToString("X8") + ").");
                    case 3:
                        return null; // the user closed the loading window; the app goes on
                    default:
                        var p = Make("slow", ExitStart, "No window after " + seconds + " seconds.");
                        p.StillStarting = true;
                        return p;
                }
            }
        }

        /// <summary>After the window closed: deletes older versions, only when this one started well.</summary>
        public void Tidy() { if (AppSignalled) _installer?.DeleteOldVersions(); }

        // ---- Problems in plain words ----

        private Problem Explain(Exception e)
        {
            var error = e.HResult & 0xFFFF;
            switch (e)
            {
                case DamagedFileException _: return Make("damaged", ExitDamaged, e.Message);
                case NotEnoughSpaceException s:
                    return Make("space", ExitSpace, s.Message, "needed", Config.Size(s.Needed), "free", Config.Size(s.Free));
                case CheckFailedException _: return Make("check", ExitCheck, e.Message);
                case Win32Exception _ when _installer != null:
                    _filesGood = false;
                    _readAll = true; // a broken exe has the right size: read every file before the next try
                    return Make("start", ExitStart, e.Message);
                case IOException _ when (error == 112 || error == 39) && _installer != null: return Explain(_installer.SpaceRanOut(e));
                // Windows says the file holds a virus: the antivirus does not let us write or read one of the programs.
                case IOException _ when (error == 225 || error == 226) && _installer != null: return Make("check", ExitCheck, e.Message);
                case IOException _ when error == 32 || error == 33 || error == 5: return Make("inuse", ExitInUse, e.Message);
                case UnauthorizedAccessException _:
                case IOException _: return Make("folder", ExitFolder, e.Message);
                default: return Make("other", ExitOther, e.GetType().Name + ": " + e.Message);
            }
        }

        private Problem Make(string kind, int exitCode, string details, params string[] pairs)
        {
            var all = new string[pairs.Length + 6];
            pairs.CopyTo(all, 0);
            var i = pairs.Length;
            all[i++] = "exe"; all[i++] = Path.GetFileName(_exe);
            all[i++] = "folder"; all[i++] = _productFolder;
            all[i++] = "drive"; all[i] = (Path.GetPathRoot(_productFolder) ?? "").TrimEnd('\\');
            return new Problem
            {
                Kind = kind, ExitCode = exitCode, Details = details,
                Title = Config.Text("error." + kind + ".title", all), Text = Config.Text("error." + kind + ".text", all),
            };
        }
    }
}
