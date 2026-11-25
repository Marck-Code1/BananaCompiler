using System.Globalization;
using BananaCompiler.Optimizer;
using BananaCompiler.Parser;

namespace BananaCompiler
{
    public partial class Form1
    {
        private TabControl tabOptimizacion = null!;
        private DataGridView dgCuadruplosOpt = null!;
        private RichTextBox rtbCodigo3DOpt = null!;
        private RichTextBox rtbCodigoPOpt = null!;
        private DataGridView dgOptimizaciones = null!;
        private DataGridView dgCostos = null!;
        private RichTextBox rtbCriteriosOpt = null!;
        private DataGridView dgFlujoDatos = null!;

        private void InitializeOptimizationView()
        {
            tabOptimizacion = new TabControl { Dock = DockStyle.Fill };

            // Subpestaña 1: Código Optimizado (Cuádruplos, 3D y Código P)
            var tabCodigoOpt = new TabPage("Código Optimizado") { Padding = new Padding(3), UseVisualStyleBackColor = true };
            var splitCodigoOpt = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                SplitterDistance = 300
            };

            dgCuadruplosOpt = CrearGridSoloLectura();
            dgCuadruplosOpt.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "#", FillWeight = 25F, ReadOnly = true });
            dgCuadruplosOpt.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Op", ReadOnly = true });
            dgCuadruplosOpt.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Arg1", ReadOnly = true });
            dgCuadruplosOpt.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Arg2", ReadOnly = true });
            dgCuadruplosOpt.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Resultado", ReadOnly = true });

            var tabSalidasOpt = new TabControl { Dock = DockStyle.Fill };
            var tab3DOpt = new TabPage("Código 3D Optimizado") { UseVisualStyleBackColor = true };
            var tabPOpt = new TabPage("Código P Optimizado") { UseVisualStyleBackColor = true };
            rtbCodigo3DOpt = CrearVisorTexto();
            rtbCodigoPOpt = CrearVisorTexto();
            tab3DOpt.Controls.Add(rtbCodigo3DOpt);
            tabPOpt.Controls.Add(rtbCodigoPOpt);
            tabSalidasOpt.Controls.Add(tab3DOpt);
            tabSalidasOpt.Controls.Add(tabPOpt);

            splitCodigoOpt.Panel1.Controls.Add(dgCuadruplosOpt);
            splitCodigoOpt.Panel2.Controls.Add(tabSalidasOpt);
            tabCodigoOpt.Controls.Add(splitCodigoOpt);

            // Subpestaña 2: Transformaciones (3.1 Locales, Ciclos, Globales, Mirilla)
            var tabTransformaciones = new TabPage("Transformaciones (3.1)") { Padding = new Padding(3), UseVisualStyleBackColor = true };
            dgOptimizaciones = CrearGridSoloLectura();
            dgOptimizaciones.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "#", FillWeight = 20F, ReadOnly = true });
            dgOptimizaciones.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Tipo", FillWeight = 45F, ReadOnly = true });
            dgOptimizaciones.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Regla", FillWeight = 85F, ReadOnly = true });
            dgOptimizaciones.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Antes", FillWeight = 90F, ReadOnly = true });
            dgOptimizaciones.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Después", FillWeight = 90F, ReadOnly = true });
            dgOptimizaciones.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Descripción", FillWeight = 130F, ReadOnly = true });
            tabTransformaciones.Controls.Add(dgOptimizaciones);

            // Subpestaña 3: Costos de Ejecución y Criterios (3.2.1 - 3.2.2)
            var tabCostos = new TabPage("Costos (3.2.1 - 3.2.2)") { Padding = new Padding(3), UseVisualStyleBackColor = true };
            var splitCostos = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                SplitterDistance = 280
            };
            dgCostos = CrearGridSoloLectura();
            dgCostos.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Métrica", FillWeight = 130F, ReadOnly = true });
            dgCostos.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Original", FillWeight = 60F, ReadOnly = true });
            dgCostos.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Optimizado", FillWeight = 60F, ReadOnly = true });
            dgCostos.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Mejora", FillWeight = 70F, ReadOnly = true });
            rtbCriteriosOpt = CrearVisorTexto();
            splitCostos.Panel1.Controls.Add(dgCostos);
            splitCostos.Panel2.Controls.Add(rtbCriteriosOpt);
            tabCostos.Controls.Add(splitCostos);

            // Subpestaña 4: Herramienta de Flujo de Datos / CFG (3.2.3)
            var tabFlujo = new TabPage("Flujo de Datos / CFG (3.2.3)") { Padding = new Padding(3), UseVisualStyleBackColor = true };
            dgFlujoDatos = CrearGridSoloLectura();
            dgFlujoDatos.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Bloque", FillWeight = 40F, ReadOnly = true });
            dgFlujoDatos.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Rango", FillWeight = 45F, ReadOnly = true });
            dgFlujoDatos.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Ciclo", FillWeight = 35F, ReadOnly = true });
            dgFlujoDatos.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Pred", FillWeight = 50F, ReadOnly = true });
            dgFlujoDatos.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Succ", FillWeight = 50F, ReadOnly = true });
            dgFlujoDatos.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "USE", FillWeight = 75F, ReadOnly = true });
            dgFlujoDatos.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "DEF", FillWeight = 75F, ReadOnly = true });
            dgFlujoDatos.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "IN", FillWeight = 75F, ReadOnly = true });
            dgFlujoDatos.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "OUT", FillWeight = 75F, ReadOnly = true });
            tabFlujo.Controls.Add(dgFlujoDatos);

            tabOptimizacion.Controls.Add(tabCodigoOpt);
            tabOptimizacion.Controls.Add(tabTransformaciones);
            tabOptimizacion.Controls.Add(tabCostos);
            tabOptimizacion.Controls.Add(tabFlujo);
            tabPage5.Controls.Add(tabOptimizacion);
        }

        private static DataGridView CrearGridSoloLectura() => new()
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            ReadOnly = true,
            RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize,
        };

        private static RichTextBox CrearVisorTexto() => new()
        {
            Dock = DockStyle.Fill,
            BackColor = SystemColors.Window,
            Font = new Font("Consolas", 9.75F),
            ReadOnly = true,
            WordWrap = false,
        };

        private void clearOptimization()
        {
            dgCuadruplosOpt.Rows.Clear();
            rtbCodigo3DOpt.Text = "";
            rtbCodigoPOpt.Text = "";
            dgOptimizaciones.Rows.Clear();
            dgCostos.Rows.Clear();
            rtbCriteriosOpt.Text = "";
            dgFlujoDatos.Rows.Clear();
        }

        private void updateOptimizacion(SyntaxNode? root, out string optInfo)
        {
            if (root is null)
            {
                optInfo = "Optimización: (sin AST)";
                return;
            }

            OptimizationResult res = CuadruplosOptimizer.Optimizar(root);

            int numero = 0;
            foreach (Cuadruplo q in res.OptimizedCuadruplos)
                dgCuadruplosOpt.Rows.Add(++numero, q.Op, q.Arg1, q.Arg2, q.Resultado);

            rtbCodigo3DOpt.Text = res.OptimizedCodigo3D;
            rtbCodigoPOpt.Text = string.Join(Environment.NewLine, res.OptimizedPCode);

            int pasoIdx = 0;
            foreach (OptimizationAction p in res.Pasos)
                dgOptimizaciones.Rows.Add(++pasoIdx, p.Tipo.ToString(), p.Regla, p.Antes, p.Despues, p.Descripcion);

            AgregarFilaCosto("Instrucciones (Cuádruplos)", res.CostoOriginal.Instrucciones, res.CostoOptimizado.Instrucciones);
            AgregarFilaCosto("Temporales (Memoria)", res.CostoOriginal.Temporales, res.CostoOptimizado.Temporales);
            AgregarFilaCosto("Variables (Memoria)", res.CostoOriginal.Variables, res.CostoOptimizado.Variables);
            AgregarFilaCosto("Accesos a Memoria", res.CostoOriginal.AccesosMemoria, res.CostoOptimizado.AccesosMemoria);
            AgregarFilaCosto("Memoria Estimada (bytes)", res.CostoOriginal.BytesMemoriaEstimados, res.CostoOptimizado.BytesMemoriaEstimados);
            AgregarFilaCosto("Presión de Registros", res.CostoOriginal.PresionRegistros, res.CostoOptimizado.PresionRegistros);
            AgregarFilaCosto("Profundidad de Pila", res.CostoOriginal.ProfundidadPila, res.CostoOptimizado.ProfundidadPila);
            AgregarFilaCosto("Costo Tiempo Ejecución", res.CostoOriginal.CostoTiempo, res.CostoOptimizado.CostoTiempo);

            int locales = res.Pasos.Count(p => p.Tipo == OptimizationType.Local);
            int ciclos = res.Pasos.Count(p => p.Tipo == OptimizationType.Ciclos);
            int globales = res.Pasos.Count(p => p.Tipo == OptimizationType.Global);
            int mirilla = res.Pasos.Count(p => p.Tipo == OptimizationType.Mirilla);

            rtbCriteriosOpt.Text =
                $"Resumen de optimizaciones (3.1): Total = {res.Pasos.Count} " +
                $"(Locales: {locales}, Ciclos: {ciclos}, Globales: {globales}, Mirilla: {mirilla}){Environment.NewLine}" +
                $"Criterios aplicados (3.2.2):{Environment.NewLine}" +
                $"1. Preservar semántica observable (E/S write, read, rand, move, clear y variables finales).{Environment.NewLine}" +
                $"2. Reducir instrucciones redundantes dentro de bloques básicos (plegado, copias, CSE, álgebra).{Environment.NewLine}" +
                $"3. Extraer invariantes fuera de ciclos (LICM) y reducir potencia (*2 -> +, ^2 -> *).{Environment.NewLine}" +
                $"4. Eliminar código inalcanzable y código muerto mediante análisis iterativo IN/OUT.{Environment.NewLine}" +
                $"5. Fusionar temporales de un solo uso y saltos redundantes en ventana de mirilla.";

            foreach (BasicBlock b in res.BloquesBasicos)
            {
                dgFlujoDatos.Rows.Add(
                    b.Nombre,
                    $"{b.Inicio + 1}..{b.Fin + 1}",
                    b.ProfundidadCiclo,
                    string.Join(",", b.Predecesores.Select(p => $"B{p}")),
                    string.Join(",", b.Sucesores.Select(s => $"B{s}")),
                    string.Join(", ", b.Use),
                    string.Join(", ", b.Def),
                    string.Join(", ", b.In),
                    string.Join(", ", b.Out));
            }

            double reduccion = res.CostoOriginal.CostoTiempo > 0
                ? (res.CostoOriginal.CostoTiempo - res.CostoOptimizado.CostoTiempo) * 100.0 / res.CostoOriginal.CostoTiempo
                : 0.0;
            optInfo = $"Optimización: {res.Pasos.Count} transformaciones | Costo: {res.CostoOriginal.CostoTiempo} -> {res.CostoOptimizado.CostoTiempo} ({reduccion:F1}% mejora)";
        }

        private void AgregarFilaCosto(string metrica, int original, int optimizado)
        {
            string mejora = original > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0:+0.0;-0.0;0.0}%", (optimizado - original) * 100.0 / original)
                : "0.0%";
            dgCostos.Rows.Add(metrica, original, optimizado, mejora);
        }
    }
}
