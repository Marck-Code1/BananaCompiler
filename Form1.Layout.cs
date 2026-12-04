namespace BananaCompiler
{
    public partial class Form1
    {
        private SplitContainer splitPrincipal = null!;
        private readonly HashSet<SplitContainer> splittersAjustados = [];

        private void InitializeResponsiveLayout()
        {
            SuspendLayout();

            WindowState = FormWindowState.Maximized;
            MinimumSize = new Size(1000, 620);

            // Oculta el RichTextBox vacío heredado del diseñador.
            richTextBox1.Visible = false;

            // Encabezado compacto superior
            var headerPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 74,
                Padding = new Padding(10, 6, 12, 4)
            };

            pictureBox1.Dock = DockStyle.Left;
            pictureBox1.Width = 58;
            pictureBox1.SizeMode = PictureBoxSizeMode.Zoom;
            pictureBox1.Margin = Padding.Empty;

            var titlePanel = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(8, 2, 8, 0)
            };
            lblLenguaje.AutoSize = true;
            lblLenguaje.Font = new Font("Segoe UI", 14.5F, FontStyle.Bold);
            lblLenguaje.Location = new Point(6, 4);

            lblSubtitle.AutoSize = true;
            lblSubtitle.Font = new Font("Segoe UI", 9.5F, FontStyle.Regular);
            lblSubtitle.Location = new Point(8, 38);

            titlePanel.Controls.Add(lblLenguaje);
            titlePanel.Controls.Add(lblSubtitle);

            label2.Dock = DockStyle.Right;
            label2.AutoSize = false;
            label2.Width = 310;
            label2.Font = new Font("Segoe UI", 9F, FontStyle.Regular);
            label2.TextAlign = ContentAlignment.MiddleRight;

            headerPanel.Controls.Add(titlePanel);
            headerPanel.Controls.Add(pictureBox1);
            headerPanel.Controls.Add(label2);

            // Etiquetas de sección compactas
            var sectionFont = new Font("Segoe UI", 10F, FontStyle.Bold);
            foreach (Label lbl in new[] { lblCodigo, lblTokens, lblTabla, lblErrores, lblErroresSintacticos, label1 })
            {
                lbl.Font = sectionFont;
                lbl.AutoSize = true;
                lbl.Dock = DockStyle.Top;
                lbl.Margin = new Padding(0, 2, 0, 2);
            }

            // Contenedor principal dividido: Izquierda (Código/Tokens/Tablas/Reporte) | Derecha (Pestañas)
            splitPrincipal = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterWidth = 6
            };

            // Lado izquierdo: 4 filas proporcionales para que todo quepa sin desbordarse
            var leftLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(8, 2, 4, 8)
            };
            leftLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            leftLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 42F)); // Código y Tokens + botones
            leftLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 23F)); // Símbolos y Errores léxicos
            leftLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 19F)); // Errores sintácticos y semánticos
            leftLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 16F)); // Reporte compacto

            // Fila 0: Programa Fuente | Archivo de Tokens
            var editorsGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = Padding.Empty
            };
            editorsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            editorsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            editorsGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var codePanel = CrearSeccionConBotones(lblCodigo, txtCode, btnCargar, btnGuardarPrograma);
            var tokensPanel = CrearSeccionConBotones(lblTokens, txtTokens, btnGuardarArchivo);
            editorsGrid.Controls.Add(codePanel, 0, 0);
            editorsGrid.Controls.Add(tokensPanel, 1, 0);

            // Fila 1: Tabla de Símbolos | Errores Léxicos
            var tablesGrid = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0, 4, 0, 0)
            };
            tablesGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            tablesGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            tablesGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            tablesGrid.Controls.Add(CrearSeccionSimple(lblTabla, dgSimbolos), 0, 0);
            tablesGrid.Controls.Add(CrearSeccionSimple(lblErrores, dgErrores), 1, 0);

            // Fila 2: Errores Sintácticos y Semánticos
            var sintacticosPanel = CrearSeccionSimple(lblErroresSintacticos, dgErroresSintacticos);
            sintacticosPanel.Margin = new Padding(0, 4, 0, 0);

            // Fila 3: Reporte (altura compacta con scroll vertical)
            txtReporte.ScrollBars = RichTextBoxScrollBars.Vertical;
            txtReporte.WordWrap = true;
            var reportePanel = CrearSeccionSimple(label1, txtReporte);
            reportePanel.Margin = new Padding(0, 4, 0, 0);

            leftLayout.Controls.Add(editorsGrid, 0, 0);
            leftLayout.Controls.Add(tablesGrid, 0, 1);
            leftLayout.Controls.Add(sintacticosPanel, 0, 2);
            leftLayout.Controls.Add(reportePanel, 0, 3);

            splitPrincipal.Panel1.Controls.Add(leftLayout);

            // Lado derecho: TabControl con Árbol, Cuádruplos, Código P, Pila y Optimización
            tabControl1.Dock = DockStyle.Fill;
            tabControl1.Margin = Padding.Empty;
            splitPrincipal.Panel2.Padding = new Padding(4, 2, 8, 8);
            splitPrincipal.Panel2.Controls.Add(tabControl1);

            Controls.Clear();
            Controls.Add(splitPrincipal);
            Controls.Add(headerPanel);

            Shown += (_, _) => AjustarProporcionesSplitters();
            tabControl1.SelectedIndexChanged += (_, _) => AjustarProporcionesSplitters();
            tabOptimizacion.SelectedIndexChanged += (_, _) => AjustarProporcionesSplitters();

            ResumeLayout(false);
            PerformLayout();
        }

        private static Panel CrearSeccionSimple(Label titulo, Control contenido)
        {
            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(2) };
            contenido.Dock = DockStyle.Fill;
            contenido.Margin = Padding.Empty;
            panel.Controls.Add(contenido);
            panel.Controls.Add(titulo);
            return panel;
        }

        private static Panel CrearSeccionConBotones(Label titulo, Control contenido, params Button[] botones)
        {
            var panel = new Panel { Dock = DockStyle.Fill, Padding = new Padding(2) };
            contenido.Dock = DockStyle.Fill;
            contenido.Margin = Padding.Empty;

            var bar = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 34,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(0, 3, 0, 0)
            };

            foreach (Button btn in botones)
            {
                btn.AutoSize = true;
                btn.MinimumSize = new Size(118, 28);
                btn.Height = 28;
                btn.Margin = new Padding(0, 0, 6, 0);
                bar.Controls.Add(btn);
            }

            panel.Controls.Add(contenido);
            panel.Controls.Add(bar);
            panel.Controls.Add(titulo);
            return panel;
        }

        private void AjustarProporcionesSplitters()
        {
            if (splitPrincipal is { IsDisposed: false, Visible: true } &&
                !splittersAjustados.Contains(splitPrincipal) &&
                splitPrincipal.Width >= 420 + 360 + splitPrincipal.SplitterWidth)
            {
                int target = (int)Math.Round(splitPrincipal.Width * 0.52);
                int max = splitPrincipal.Width - 360 - splitPrincipal.SplitterWidth;
                splitPrincipal.SplitterDistance = Math.Clamp(target, 420, max);
                splitPrincipal.Panel1MinSize = 420;
                splitPrincipal.Panel2MinSize = 360;
                splittersAjustados.Add(splitPrincipal);
            }

            AplicarRatioSplitter(splitArbolNotaciones, 0.55);
            AplicarRatioSplitter(splitCuadruplos, 0.55);
            AplicarRatioSplitter(splitCodigoOpt, 0.50);
            AplicarRatioSplitter(splitCostos, 0.55);
            AplicarRatioSplitter(splitCodigoObjeto, 0.65);
        }

        private void AplicarRatioSplitter(SplitContainer? split, double ratio)
        {
            if (split is null || split.IsDisposed || !split.Visible || splittersAjustados.Contains(split))
                return;

            int total = split.Orientation == Orientation.Vertical ? split.Width : split.Height;
            int min = split.Panel1MinSize;
            int max = total - split.Panel2MinSize - split.SplitterWidth;
            if (max <= min)
                return;

            int target = (int)Math.Round(total * ratio);
            split.SplitterDistance = Math.Clamp(target, min, max);
            splittersAjustados.Add(split);
        }
    }
}
