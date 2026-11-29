using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("本机服务管理器安装程序")]
[assembly: AssemblyProduct("本机服务管理器")]
[assembly: AssemblyCompany("isCoco0076")]

namespace LocalServiceManager.Installation
{
    internal static class Setup
    {
        private const string Title = "本机服务管理器安装程序";
        private static readonly string[] Programs = { "ServiceManager.exe", "ServiceManager.Core.dll", "csm.exe" };

        [STAThread]
        private static int Main()
        {
            Application.EnableVisualStyles();
            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (String.IsNullOrWhiteSpace(documents) || String.IsNullOrWhiteSpace(desktop))
            {
                MessageBox.Show("无法找到当前用户的文档或桌面目录。", Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }

            string destination = Path.Combine(documents, "Codex", "ServiceManager");
            string prompt = "将为当前 Windows 用户安装本机服务管理器。\r\n\r\n" + destination +
                "\r\n\r\n安装会创建桌面快捷方式，保留已有服务配置和日志。";
            if (MessageBox.Show(prompt, Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK)
                return 0;

            try
            {
                using (var user = WindowsIdentity.GetCurrent())
                using (var setupLock = new Mutex(false, @"Local\LocalServiceManager.Setup." + user.User.Value))
                {
                    bool locked;
                    try { locked = setupLock.WaitOne(0); }
                    catch (AbandonedMutexException) { locked = true; }
                    if (!locked) throw new InvalidOperationException("已有安装程序正在运行，请等待其退出。");
                    try { Install(destination, desktop); }
                    finally { setupLock.ReleaseMutex(); }
                }
            }
            catch (Exception error)
            {
                MessageBox.Show(error.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }

            MessageBox.Show("安装完成。请双击桌面的“本机服务管理器”启动。", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }

        private sealed class FileChange
        {
            internal string Target;
            internal string Prepared;
            internal string Backup;
            internal bool Existed;
            internal bool Applied;

            internal void Apply()
            {
                Existed = File.Exists(Target);
                if (Existed) File.Replace(Prepared, Target, Backup);
                else File.Move(Prepared, Target);
                Applied = true;
            }

            internal void RollBack()
            {
                if (File.Exists(Backup))
                {
                    if (File.Exists(Target)) File.Replace(Backup, Target, null);
                    else File.Move(Backup, Target);
                }
                else if (Applied && !Existed) File.Delete(Target);
            }
        }

        internal static void Install(string destination, string desktop)
        {
            string[] names = Programs.Concat(new[] { "LICENSE", "CODEX-USAGE.md", "Uninstall.ps1" }).ToArray();
            var files = new List<FileChange>();
            Directory.CreateDirectory(destination);
            Directory.CreateDirectory(desktop);
            string targetProgram = Path.Combine(destination, "ServiceManager.exe");
            string shortcutPath = Path.Combine(desktop, "本机服务管理器.lnk");
            string nonce = Guid.NewGuid().ToString("N");
            string temporaryShortcut = Path.Combine(desktop, "LocalServiceManager-" + nonce + ".lnk");
            bool keepBackups = false;

            try
            {
                foreach (string name in names)
                {
                    string target = Path.Combine(destination, name);
                    if (name == "CODEX-USAGE.md" && File.Exists(target)) continue;
                    byte[] content = EmbeddedFile(name);
                    if (File.Exists(target) && File.ReadAllBytes(target).SequenceEqual(content)) continue;
                    var file = new FileChange { Target = target, Prepared = target + ".install-" + nonce, Backup = target + ".backup-" + nonce };
                    files.Add(file);
                    File.WriteAllBytes(file.Prepared, content);
                }

                if (files.Any(file => Programs.Contains(Path.GetFileName(file.Target))) && ManagerRunningAt(destination))
                    throw new InvalidOperationException("请先停止托管服务并关闭管理器窗口，再安装新版。");

                PrepareShortcut(shortcutPath, temporaryShortcut, targetProgram, destination);
                foreach (FileChange file in files) file.Apply();
                if (File.Exists(shortcutPath)) File.Replace(temporaryShortcut, shortcutPath, null);
                else File.Move(temporaryShortcut, shortcutPath);
            }
            catch (Exception error)
            {
                try
                {
                    for (int index = files.Count - 1; index >= 0; --index) files[index].RollBack();
                }
                catch (Exception rollbackError)
                {
                    keepBackups = true;
                    throw new InvalidOperationException("安装未完成，原文件备份保存在安装目录。\r\n" + error.Message + "\r\n" + rollbackError.Message, error);
                }
                throw;
            }
            finally
            {
                TryDelete(temporaryShortcut);
                foreach (FileChange file in files)
                {
                    TryDelete(file.Prepared);
                    if (!keepBackups) TryDelete(file.Backup);
                }
            }
        }

        private static byte[] EmbeddedFile(string name)
        {
            using (var stream = typeof(Setup).Assembly.GetManifestResourceStream("payload." + name))
            {
                if (stream == null) throw new InvalidDataException("安装包缺少文件：" + name);
                using (var content = new MemoryStream())
                {
                    stream.CopyTo(content);
                    return content.ToArray();
                }
            }
        }

        private static bool ManagerRunningAt(string destination)
        {
            foreach (string name in new[] { "ServiceManager", "csm" })
            {
                foreach (var process in Process.GetProcessesByName(name))
                {
                    using (process)
                    {
                        string path;
                        try { path = process.MainModule.FileName; }
                        catch (Win32Exception) { continue; }
                        catch (InvalidOperationException) { continue; }
                        if (String.Equals(Path.GetDirectoryName(path), destination, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                }
            }
            return false;
        }

        private static void PrepareShortcut(string existing, string temporary, string program, string destination)
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            try
            {
                if (File.Exists(existing))
                {
                    dynamic old = shell.CreateShortcut(existing);
                    try
                    {
                        if (!String.Equals((string)old.TargetPath, program, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException("桌面上已存在同名快捷方式，安装程序未替换它。");
                    }
                    finally { Marshal.FinalReleaseComObject(old); }
                }

                dynamic shortcut = shell.CreateShortcut(temporary);
                try
                {
                    shortcut.TargetPath = program;
                    shortcut.Arguments = "--open";
                    shortcut.WorkingDirectory = destination;
                    shortcut.Description = "启动本机服务管理器";
                    shortcut.Save();
                }
                finally { Marshal.FinalReleaseComObject(shortcut); }
            }
            finally { Marshal.FinalReleaseComObject(shell); }
        }

        private static void TryDelete(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
