using BananaCompiler.CodeGen;
using BananaCompiler.Optimizer;
using BananaCompiler.Parser;

namespace BananaCompiler
{
    public partial class Form1
    {
        private TabPage tabCodigoObjeto = null!;
        private SplitContainer splitCodigoObjeto = null!;
        private RichTextBox rtbEnsamblador = null!;
        private RichTextBox rtbLogBuild = null!;
        private TextBox txtNombreApp = null!;
        private CheckBox chkUsarOptimizado = null!;
        private Button btnCompilarEjecutar = null!;
        private Button btnSoloGenerarObj = null!;
        private Button btnAbrirApps = null!;

        private IReadOnlyList<Cuadruplo> lastRawCuadruplos = [];
        private IReadOnlyList<Cuadruplo> lastOptimizedCuadruplos = [];
        private IReadOnlyList<SymbolAssignment> lastScopedSymbols = [];
        private bool canBuildNative;

        private void InitializeObjectCodeView()
        {
            tabCodigoObjeto = new TabPage("Código Objeto")
            {
                Padding = new Padding(4),
                UseVisualStyleBackColor = true
            };

            var toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 38,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(2, 4, 2, 2)
            };

            var lblNombre = new Label
            {
                Text = "App:",
                AutoSize = true,
                Margin = new Padding(0, 6, 4, 0)
            };

            txtNombreApp = new TextBox
            {
                Text = "ProgramaBanana",
                Width = 140,
                Margin = new Padding(0, 3, 8, 0)
            };

            chkUsarOptimizado = new CheckBox
            {
                Text = "Usar optimizado",
                Checked = true,
                AutoSize = true,
                Margin = new Padding(0, 5, 10, 0)
            };
            chkUsarOptimizado.CheckedChanged += (_, _) => RefreshAssemblyPreview();

            btnCompilarEjecutar = new Button
            {
                Text = "Compilar y Ejecutar",
                AutoSize = true,
                MinimumSize = new Size(132, 26),
                Height = 26,
                Enabled = false,
                Margin = new Padding(0, 1, 6, 0)
            };
            btnCompilarEjecutar.Click += (_, _) => EjecutarCompilacionNativa(launchAfterBuild: true);

            btnSoloGenerarObj = new Button
            {
                Text = "Generar .obj / .exe",
                AutoSize = true,
                MinimumSize = new Size(124, 26),
                Height = 26,
                Enabled = false,
                Margin = new Padding(0, 1, 6, 0)
            };
            btnSoloGenerarObj.Click += (_, _) => EjecutarCompilacionNativa(launchAfterBuild: false);

            btnAbrirApps = new Button
            {
                Text = "Carpeta Apps",
                AutoSize = true,
                MinimumSize = new Size(100, 26),
                Height = 26,
                Margin = new Padding(0, 1, 0, 0)
            };
            btnAbrirApps.Click += (_, _) => NativeBuildService.OpenFolder(NativeBuildService.GetAppsRootDirectory());

            toolbar.Controls.Add(lblNombre);
            toolbar.Controls.Add(txtNombreApp);
            toolbar.Controls.Add(chkUsarOptimizado);
            toolbar.Controls.Add(btnCompilarEjecutar);
            toolbar.Controls.Add(btnSoloGenerarObj);
            toolbar.Controls.Add(btnAbrirApps);

            splitCodigoObjeto = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                Panel1MinSize = 120,
                Panel2MinSize = 90
            };

            rtbEnsamblador = CrearVisorTexto();
            rtbLogBuild = CrearVisorTexto();

            var lblAsm = new Label { Text = "Ensamblador NASM x86-64 (win64)", Dock = DockStyle.Top, AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold) };
            var lblLog = new Label { Text = "Proceso de Ensamblado (NASM) y Enlazado (Linker)", Dock = DockStyle.Top, AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold) };

            splitCodigoObjeto.Panel1.Controls.Add(rtbEnsamblador);
            splitCodigoObjeto.Panel1.Controls.Add(lblAsm);
            splitCodigoObjeto.Panel2.Controls.Add(rtbLogBuild);
            splitCodigoObjeto.Panel2.Controls.Add(lblLog);

            tabCodigoObjeto.Controls.Add(splitCodigoObjeto);
            tabCodigoObjeto.Controls.Add(toolbar);
            tabControl1.TabPages.Add(tabCodigoObjeto);
        }

        private void clearObjectCode()
        {
            lastRawCuadruplos = [];
            lastOptimizedCuadruplos = [];
            lastScopedSymbols = [];
            canBuildNative = false;
            rtbEnsamblador.Text = "";
            rtbLogBuild.Text = "";
            btnCompilarEjecutar.Enabled = false;
            btnSoloGenerarObj.Enabled = false;
        }

        private void updateObjectCode(SyntaxNode? root, IReadOnlyList<SymbolAssignment> simbolos, bool hasErrors)
        {
            if (root is null)
            {
                clearObjectCode();
                return;
            }

            lastRawCuadruplos = CuadruplosGenerator.Generar(root);
            lastOptimizedCuadruplos = CuadruplosOptimizer.Optimizar(root).OptimizedCuadruplos;
            lastScopedSymbols = simbolos;
            canBuildNative = !hasErrors;

            btnCompilarEjecutar.Enabled = canBuildNative;
            btnSoloGenerarObj.Enabled = canBuildNative;

            RefreshAssemblyPreview();

            if (hasErrors)
            {
                rtbLogBuild.Text = "Corrige los errores léxicos, sintácticos o semánticos antes de generar el .obj y .exe.";
            }
            else if (string.IsNullOrWhiteSpace(rtbLogBuild.Text))
            {
                rtbLogBuild.Text = "Listo para ensamblar con NASM (-f win64) y enlazar a .exe. Presiona 'Compilar y Ejecutar' o 'Generar .obj / .exe'.";
            }
        }

        private void RefreshAssemblyPreview()
        {
            IReadOnlyList<Cuadruplo> source = chkUsarOptimizado.Checked
                ? lastOptimizedCuadruplos
                : lastRawCuadruplos;

            if (source.Count == 0 && lastScopedSymbols.Count == 0)
            {
                rtbEnsamblador.Text = "";
                return;
            }

            ObjectCodeResult result = ObjectCodeGenerator.Generar(
                source,
                lastScopedSymbols,
                txtNombreApp.Text);
            rtbEnsamblador.Text = result.AssemblyCode;
        }

        private void EjecutarCompilacionNativa(bool launchAfterBuild)
        {
            if (!canBuildNative)
                return;

            RefreshAssemblyPreview();
            NativeBuildResult build = NativeBuildService.Build(
                txtNombreApp.Text,
                txtCode.Text,
                rtbEnsamblador.Text);

            rtbLogBuild.Text = build.BuildLog;
            tabControl1.SelectedTab = tabCodigoObjeto;

            if (launchAfterBuild && build.ExecutableLinked && build.ExePath is not null)
                NativeBuildService.LaunchInTerminal(build.ExePath);
        }
    }
}
