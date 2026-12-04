using System.Diagnostics;
using System.Text;

namespace BananaCompiler.CodeGen;

/// <summary>Resultado del proceso de ensamblado (NASM) y enlazado (Linker) en Windows 11.</summary>
public sealed record NativeBuildResult(
    bool AsmWritten,
    bool ObjectGenerated,
    bool ExecutableLinked,
    string OutputDirectory,
    string AsmPath,
    string? ObjPath,
    string? ExePath,
    string BuildLog);

/// <summary>
/// Orquesta la escritura del archivo .asm, la generación de código objeto (.obj) con NASM
/// y el enlazado a ejecutable nativo (.exe) dentro de la carpeta Apps/.
/// </summary>
public static class NativeBuildService
{
    public static string GetAppsRootDirectory()
    {
        string baseDir = AppContext.BaseDirectory;
        string? repoRoot = TryFindProjectDirectory(baseDir);
        string root = repoRoot ?? baseDir;
        string appsDir = Path.Combine(root, "Apps");
        Directory.CreateDirectory(appsDir);
        return appsDir;
    }

    public static string SanitizeProgramName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "ProgramaBanana";

        char[] invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char c in name.Trim())
            sb.Append(invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c);

        string result = sb.ToString().Trim('_');
        return string.IsNullOrEmpty(result) ? "ProgramaBanana" : result;
    }

    public static NativeBuildResult Build(string programName, string sourceCode, string assemblyCode)
    {
        string safeName = SanitizeProgramName(programName);
        string appDir = Path.Combine(GetAppsRootDirectory(), safeName);
        Directory.CreateDirectory(appDir);

        string bananaPath = Path.Combine(appDir, $"{safeName}.banana");
        string asmPath = Path.Combine(appDir, $"{safeName}.asm");
        string objPath = Path.Combine(appDir, $"{safeName}.obj");
        string exePath = Path.Combine(appDir, $"{safeName}.exe");

        var log = new StringBuilder();
        log.AppendLine($"=== Compilación nativa: {safeName} ===");
        log.AppendLine($"Carpeta: {appDir}");
        log.AppendLine();

        File.WriteAllText(bananaPath, sourceCode, Encoding.UTF8);
        File.WriteAllText(asmPath, assemblyCode, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        log.AppendLine($"[1/3] Fuente guardado: {Path.GetFileName(bananaPath)}");
        log.AppendLine($"[1/3] Ensamblador NASM generado: {Path.GetFileName(asmPath)} ({new FileInfo(asmPath).Length} bytes)");

        // Paso 2: Ensamblar .asm -> .obj con NASM
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string? nasmExe = FindTool("nasm.exe", [
            @"C:\Program Files\NASM\nasm.exe",
            @"C:\Program Files (x86)\NASM\nasm.exe",
            @"C:\NASM\nasm.exe",
            Path.Combine(localAppData, "Programs", "NASM", "nasm.exe"),
            Path.Combine(localAppData, "Microsoft", "WinGet", "Links", "nasm.exe")
        ]);

        if (nasmExe is null)
        {
            log.AppendLine();
            log.AppendLine("[2/3] ERROR: No se encontró 'nasm.exe' en el PATH ni en rutas estándar.");
            log.AppendLine("      Instala NASM (https://www.nasm.us/) o agrégalo al PATH para generar el archivo .obj.");
            return new NativeBuildResult(
                AsmWritten: true,
                ObjectGenerated: false,
                ExecutableLinked: false,
                OutputDirectory: appDir,
                AsmPath: asmPath,
                ObjPath: null,
                ExePath: null,
                BuildLog: log.ToString());
        }

        (int nasmExit, string nasmOut, string nasmErr) = RunProcess(
            nasmExe,
            $"-f win64 \"{asmPath}\" -o \"{objPath}\"",
            appDir);

        if (nasmExit != 0 || !File.Exists(objPath))
        {
            log.AppendLine($"[2/3] ERROR en NASM (código {nasmExit}):");
            if (!string.IsNullOrWhiteSpace(nasmErr)) log.AppendLine(nasmErr.Trim());
            if (!string.IsNullOrWhiteSpace(nasmOut)) log.AppendLine(nasmOut.Trim());
            return new NativeBuildResult(
                AsmWritten: true,
                ObjectGenerated: false,
                ExecutableLinked: false,
                OutputDirectory: appDir,
                AsmPath: asmPath,
                ObjPath: null,
                ExePath: null,
                BuildLog: log.ToString());
        }

        long objBytes = new FileInfo(objPath).Length;
        log.AppendLine($"[2/3] Código objeto generado (NASM): {Path.GetFileName(objPath)} ({objBytes} bytes)");

        // Paso 3: Enlazar .obj -> .exe con gcc o clang
        string? linkerExe = FindTool("gcc.exe", [
            @"C:\msys64\ucrt64\bin\gcc.exe",
            @"C:\msys64\mingw64\bin\gcc.exe",
            @"C:\MinGW\bin\gcc.exe",
            Path.Combine(localAppData, "Microsoft", "WinGet", "Links", "gcc.exe")
        ]) ?? FindTool("clang.exe", [
            @"C:\Program Files\LLVM\bin\clang.exe",
            Path.Combine(localAppData, "Microsoft", "WinGet", "Links", "clang.exe")
        ]);

        if (linkerExe is null)
        {
            log.AppendLine();
            log.AppendLine("[3/3] AVISO: Se generó el .obj correctamente, pero no se encontró un linker ('gcc.exe' o 'clang.exe') en el PATH.");
            log.AppendLine($"      Puedes enlazar manualmente: gcc \"{objPath}\" -o \"{exePath}\"");
            return new NativeBuildResult(
                AsmWritten: true,
                ObjectGenerated: true,
                ExecutableLinked: false,
                OutputDirectory: appDir,
                AsmPath: asmPath,
                ObjPath: objPath,
                ExePath: null,
                BuildLog: log.ToString());
        }

        (int linkExit, string linkOut, string linkErr) = RunProcess(
            linkerExe,
            $"\"{objPath}\" -o \"{exePath}\"",
            appDir);

        if (linkExit != 0 || !File.Exists(exePath))
        {
            log.AppendLine($"[3/3] ERROR en el linker ({Path.GetFileName(linkerExe)}, código {linkExit}):");
            if (!string.IsNullOrWhiteSpace(linkErr)) log.AppendLine(linkErr.Trim());
            if (!string.IsNullOrWhiteSpace(linkOut)) log.AppendLine(linkOut.Trim());
            return new NativeBuildResult(
                AsmWritten: true,
                ObjectGenerated: true,
                ExecutableLinked: false,
                OutputDirectory: appDir,
                AsmPath: asmPath,
                ObjPath: objPath,
                ExePath: null,
                BuildLog: log.ToString());
        }

        long exeBytes = new FileInfo(exePath).Length;
        log.AppendLine($"[3/3] Ejecutable enlazado ({Path.GetFileName(linkerExe)}): {Path.GetFileName(exePath)} ({exeBytes} bytes)");
        log.AppendLine();
        log.AppendLine("Compilación nativa completada con éxito.");

        return new NativeBuildResult(
            AsmWritten: true,
            ObjectGenerated: true,
            ExecutableLinked: true,
            OutputDirectory: appDir,
            AsmPath: asmPath,
            ObjPath: objPath,
            ExePath: exePath,
            BuildLog: log.ToString());
    }

    public static void LaunchInTerminal(string exePath)
    {
        if (!File.Exists(exePath))
            return;

        Process.Start(new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c \"\"{exePath}\" & echo. & pause\"",
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? Environment.CurrentDirectory,
            UseShellExecute = true
        });
    }

    public static void OpenFolder(string folderPath)
    {
        if (!Directory.Exists(folderPath))
            Directory.CreateDirectory(folderPath);

        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{folderPath}\"",
            UseShellExecute = true
        });
    }

    private static string? TryFindProjectDirectory(string startDir)
    {
        var dir = new DirectoryInfo(startDir);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "BananaCompiler.csproj")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }

    private static string? FindTool(string fileName, string[] fallbackPaths)
    {
        EnvironmentVariableTarget[] targets =
        [
            EnvironmentVariableTarget.Process,
            EnvironmentVariableTarget.User,
            EnvironmentVariableTarget.Machine
        ];

        foreach (EnvironmentVariableTarget target in targets)
        {
            string? pathEnv = Environment.GetEnvironmentVariable("PATH", target);
            if (string.IsNullOrEmpty(pathEnv))
                continue;

            foreach (string rawEntry in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string entry = Environment.ExpandEnvironmentVariables(rawEntry.Trim().Trim('"'));
                if (string.IsNullOrEmpty(entry))
                    continue;

                string candidate = Path.Combine(entry, fileName);
                if (File.Exists(candidate))
                    return candidate;
            }
        }

        return fallbackPaths.FirstOrDefault(File.Exists);
    }

    private static (int ExitCode, string StdOut, string StdErr) RunProcess(string fileName, string arguments, string workingDir)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = workingDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };

        process.Start();
        string stdOut = process.StandardOutput.ReadToEnd();
        string stdErr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, stdOut, stdErr);
    }
}
