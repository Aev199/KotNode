using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using KotNode.Core;
using ModelJson=KotNode.Core.Json;

namespace KotNode.AutoCAD
{
	internal sealed class ParametersDialog : Form
	{
		private readonly AssemblyMark mark;

		private readonly DataGridView paramsGrid = MakeGrid();

		private readonly DataGridView bindingsGrid = MakeGrid();

		private readonly DataGridView rulesGrid = MakeGrid();

		private readonly DataGridView contoursGrid = MakeGrid();

		private readonly DataGridView rebarGrid = MakeGrid();

		private readonly ComboBox groupFilter = new ComboBox
		{
			DropDownStyle = ComboBoxStyle.DropDownList,
			Width = 180
		};

		private readonly ComboBox parameterMode = new ComboBox
		{
			DropDownStyle = ComboBoxStyle.DropDownList,
			Width = 145
		};

		private readonly TextBox parameterSearch = new TextBox
		{
			Width = 180
		};

		private readonly Label parameterCount = new Label
		{
			AutoSize = true,
			Margin = new Padding(3, 7, 3, 3)
		};

		private bool loadingParameters;

		private static readonly Dictionary<string, string> RuleNames = new Dictionary<string, string>
		{
			{ "OffsetFromPart", "Смещение и 3D-углы (Rx, Ry, Rz)" },
			{ "OnPipeSurface", "Привязка к поверхности трубы" },
			{ "OnSupportFace", "Размещение по плоскости листа / двутавра" },
			{ "CircularArray", "Круговой массив" },
			{ "LinearArray", "Линейный массив" },
			{ "RectangularArray", "Прямоугольная сетка XY опоры" }
		};

		private static DataGridView MakeGrid()
		{
			return new DataGridView
			{
				Dock = DockStyle.Fill,
				AllowUserToAddRows = false,
				AllowUserToDeleteRows = false,
				SelectionMode = DataGridViewSelectionMode.FullRowSelect,
				MultiSelect = false,
				AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None,
				AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None,
				AllowUserToResizeRows = false,
				RowHeadersVisible = false,
				BackgroundColor = Color.White
			};
		}

		public ParametersDialog(AssemblyMark mark)
		{
			ParametersDialog parametersDialog = this;
			Diagnostics.Step("Параметры: создание формы и столбцов");
			SuspendLayout();
			this.mark = mark;
			if (mark.Parameters == null)
			{
				mark.Parameters = new List<MarkParameter>();
			}
			foreach (MarkParameter parameter in mark.Parameters)
			{
				if (string.IsNullOrWhiteSpace(parameter.Group))
				{
					parameter.Group = ParameterGroups.Suggest(parameter);
				}
			}
			if (mark.Bindings == null)
			{
				mark.Bindings = new List<PartBinding>();
			}
			if (mark.RebarBindings == null)
			{
				mark.RebarBindings = new List<RebarPathBinding>();
			}
			if (mark.PolygonBindings == null)
			{
				mark.PolygonBindings = new List<PolygonBinding>();
			}
			if (mark.PlacementRules == null)
			{
				mark.PlacementRules = new List<PlacementRule>();
			}
			base.AutoScaleMode = AutoScaleMode.Dpi;
			Text = "Параметры и формулы семейства — " + mark.Code;
			Font = new Font("Segoe UI", 9f);
			base.Width = 920;
			base.Height = 580;
			MinimumSize = new Size(760, 460);
			base.StartPosition = FormStartPosition.CenterParent;
			base.ShowInTaskbar = false;
			base.MinimizeBox = false;
			TabControl tabControl = new TabControl
			{
				Dock = DockStyle.Fill
			};
			tabControl.TabPages.Add(BuildParamsTab());
			tabControl.TabPages.Add(BuildBindingsTab());
			tabControl.TabPages.Add(BuildRulesTab());
			tabControl.TabPages.Add(BuildContoursTab());
			tabControl.TabPages.Add(BuildRebarTab());
			FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel
			{
				Dock = DockStyle.Bottom,
				Height = 44,
				AutoSize = false,
				WrapContents = false,
				FlowDirection = FlowDirection.RightToLeft,
				Padding = new Padding(6)
			};
			Button button = new Button
			{
				Text = "Применить и перестроить",
				AutoSize = true,
				Height = 28,
				FlatStyle = FlatStyle.System
			};
			Button button2 = new Button
			{
				Text = "Отмена",
				DialogResult = DialogResult.Cancel,
				AutoSize = true,
				Height = 28,
				FlatStyle = FlatStyle.System
			};
			button.Click += delegate
			{
				try
				{
					parametersDialog.ReadParamsFromGrid();
					ParametricEngine.Solve(ModelJson.Copy(mark));
					parametersDialog.DialogResult = DialogResult.OK;
					parametersDialog.Close();
				}
				catch (Exception ex)
				{
					MessageBox.Show(ex.Message, "Ошибка формул", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
				}
			};
			flowLayoutPanel.Controls.Add(button);
			flowLayoutPanel.Controls.Add(button2);
			base.Controls.Add(tabControl);
			base.Controls.Add(flowLayoutPanel);
			base.AcceptButton = button;
			base.CancelButton = button2;
			SetWidths(paramsGrid, 140, 220, 110, 250, 60, 170);
			SetWidths(bindingsGrid, 260, 230, 340);
			SetWidths(rulesGrid, 220, 250, 200, 200, 110, 260);
			SetWidths(contoursGrid, 320, 150, 190);
			SetWidths(rebarGrid, 290, 90, 90, 310);
			KnotTheme.Surface(this);
			KnotTheme.Primary(button);
			ResumeLayout(performLayout: false);
			Diagnostics.Step("Параметры: форма создана");
		}

		private static void SetWidths(DataGridView grid, params int[] widths)
		{
			for (int i = 0; i < grid.Columns.Count; i++)
			{
				grid.Columns[i].AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
				grid.Columns[i].Width = widths[i];
				grid.Columns[i].SortMode = DataGridViewColumnSortMode.NotSortable;
			}
		}

		protected override void OnLoad(EventArgs e)
		{
			Diagnostics.Step("Параметры: загрузка строк");
			LoadGrids();
			base.OnLoad(e);
			Diagnostics.Step("Параметры: строки загружены");
		}

		protected override void OnShown(EventArgs e)
		{
			Diagnostics.Step("Параметры: окно показано");
			base.OnShown(e);
			if (!base.IsDisposed && base.Visible)
			{
				BringToFront();
				Activate();
			}
		}

		private void EditSafely(Action action)
		{
			try
			{
				action();
			}
			catch (Exception ex)
			{
				MessageBox.Show(ex.Message, "Параметры", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
			}
		}

		private TabPage BuildParamsTab()
		{
			TabPage tabPage = new TabPage("Параметры узла")
			{
				Padding = new Padding(4)
			};
			FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel
			{
				Dock = DockStyle.Top,
				AutoSize = true,
				WrapContents = true
			};
			Button button = new Button
			{
				Text = "+ Параметр",
				AutoSize = true,
				Height = 26,
				FlatStyle = FlatStyle.System
			};
			Button button2 = new Button
			{
				Text = "Удалить",
				AutoSize = true,
				Height = 26,
				FlatStyle = FlatStyle.System
			};
			button.Click += delegate
			{
				EditSafely(delegate
				{
					ReadParamsFromGrid();
					string name;
					for (name = "P" + (mark.Parameters.Count + 1); mark.Parameters.Any((MarkParameter p) => p.Name == name); name += "_")
					{
					}
					string text = ((groupFilter.SelectedIndex > 0) ? Convert.ToString(groupFilter.SelectedItem) : "Общие");
					mark.Parameters.Add(new MarkParameter
					{
						Name = name,
						Label = "Параметр",
						Value = 100.0,
						Group = text
					});
					parameterSearch.Text = "";
					parameterMode.SelectedIndex = 0;
					LoadGrids();
				});
			};
			button2.Click += delegate
			{
				EditSafely(delegate
				{
					if (paramsGrid.CurrentRow != null)
					{
						MarkParameter item = (MarkParameter)paramsGrid.CurrentRow.Tag;
						ReadParamsFromGrid();
						mark.Parameters.Remove(item);
						LoadGrids();
					}
				});
			};
			groupFilter.Items.Add("Все группы");
			groupFilter.SelectedIndex = 0;
			parameterMode.Items.AddRange(new object[3] { "Все параметры", "Вводимые", "Вычисляемые" });
			parameterMode.SelectedIndex = 0;
			groupFilter.SelectedIndexChanged += delegate
			{
				FilterParameters();
			};
			parameterMode.SelectedIndexChanged += delegate
			{
				FilterParameters();
			};
			parameterSearch.TextChanged += delegate
			{
				FilterParameters();
			};
			flowLayoutPanel.Controls.Add(button);
			flowLayoutPanel.Controls.Add(button2);
			flowLayoutPanel.Controls.Add(new Label
			{
				Text = "Группа",
				AutoSize = true,
				Margin = new Padding(6, 7, 3, 3)
			});
			flowLayoutPanel.Controls.Add(groupFilter);
			flowLayoutPanel.Controls.Add(parameterMode);
			flowLayoutPanel.Controls.Add(new Label
			{
				Text = "Поиск",
				AutoSize = true,
				Margin = new Padding(6, 7, 3, 3)
			});
			flowLayoutPanel.Controls.Add(parameterSearch);
			flowLayoutPanel.Controls.Add(parameterCount);
			paramsGrid.Columns.Add("Name", "Имя");
			paramsGrid.Columns.Add("Label", "Описание");
			paramsGrid.Columns.Add("Value", "Значение");
			paramsGrid.Columns.Add("Formula", "Формула (необяз.)");
			paramsGrid.Columns.Add("Unit", "Ед.");
			paramsGrid.Columns.Add("Group", "Группа");
			tabPage.Controls.Add(paramsGrid);
			tabPage.Controls.Add(flowLayoutPanel);
			return tabPage;
		}

		private void FilterParameters()
		{
			if (!loadingParameters)
			{
				EditSafely(delegate
				{
					ReadParamsFromGrid();
					LoadParameters();
				});
			}
		}

		private void LoadParameters()
		{
			loadingParameters = true;
			try
			{
				string selected = ((groupFilter.SelectedIndex > 0) ? Convert.ToString(groupFilter.SelectedItem) : null);
				groupFilter.Items.Clear();
				groupFilter.Items.Add("Все группы");
				foreach (string item in from x in mark.Parameters.Select((MarkParameter p) => p.Group ?? "").Distinct()
					orderby x
					select x)
				{
					if (!string.IsNullOrWhiteSpace(item))
					{
						groupFilter.Items.Add(item);
					}
				}
				groupFilter.SelectedIndex = ((selected != null && groupFilter.Items.Contains(selected)) ? groupFilter.Items.IndexOf(selected) : 0);
				if (selected != null && groupFilter.SelectedIndex == 0)
				{
					groupFilter.Items.Add(selected);
					groupFilter.SelectedItem = selected;
				}
				paramsGrid.Rows.Clear();
				foreach (MarkParameter item2 in mark.Parameters.Where((MarkParameter p) => ParameterGroups.Matches(p, selected, parameterSearch.Text, parameterMode.SelectedIndex)))
				{
					int index = paramsGrid.Rows.Add(item2.Name, item2.Label, item2.Value.ToString("R", CultureInfo.InvariantCulture), item2.Formula ?? "", item2.Unit ?? "мм", item2.Group ?? "");
					paramsGrid.Rows[index].Tag = item2;
					paramsGrid.Rows[index].Cells[2].ReadOnly = item2.IsComputed;
					paramsGrid.Rows[index].Cells[3].ReadOnly = item2.BeamPartId.HasValue;
					if (item2.IsComputed)
					{
						paramsGrid.Rows[index].Cells[2].Style.BackColor = Color.WhiteSmoke;
					}
				}
				parameterCount.Text = paramsGrid.Rows.Count + " / " + mark.Parameters.Count;
			}
			finally
			{
				loadingParameters = false;
			}
		}

		private TabPage BuildBindingsTab()
		{
			TabPage obj = new TabPage("Привязка размеров деталей")
			{
				Padding = new Padding(4)
			};
			FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel
			{
				Dock = DockStyle.Top,
				AutoSize = true
			};
			Button button = new Button
			{
				Text = "+ Привязка размера",
				AutoSize = true,
				Height = 26,
				FlatStyle = FlatStyle.System
			};
			Button button2 = new Button
			{
				Text = "Удалить",
				AutoSize = true,
				Height = 26,
				FlatStyle = FlatStyle.System
			};
			button.Click += delegate
			{
				EditSafely(AddBinding);
			};
			button2.Click += delegate
			{
				EditSafely(delegate
				{
					if (bindingsGrid.CurrentRow != null)
					{
						ReadParamsFromGrid();
						mark.Bindings.RemoveAt(bindingsGrid.CurrentRow.Index);
						LoadGrids();
					}
				});
			};
			flowLayoutPanel.Controls.Add(button);
			flowLayoutPanel.Controls.Add(button2);
			bindingsGrid.ReadOnly = true;
			bindingsGrid.Columns.Add("Part", "Деталь");
			bindingsGrid.Columns.Add("Prop", "Свойство");
			bindingsGrid.Columns.Add("Formula", "Формула");
			obj.Controls.Add(bindingsGrid);
			obj.Controls.Add(flowLayoutPanel);
			return obj;
		}

		private void AddBinding()
		{
			if (mark.Parts.Count == 0)
			{
				MessageBox.Show("В марке нет деталей.");
				return;
			}
			Fields f = new Fields("Новая привязка размера детали");
			try
			{
				Dictionary<string, string> options = mark.Parts.ToDictionary((PartDefinition p) => p.Id.ToString(), (PartDefinition p) => (string.IsNullOrEmpty(p.Position) ? "" : ("Поз." + p.Position + " ")) + p.Name + " (" + p.Kind.ToString() + ")");
				f.Choice("Деталь", "part", options, mark.Parts[0].Id.ToString());
				Dictionary<string, string> dictionary = new Dictionary<string, string>
				{
					{ "Pipe.OuterDiameter", "Труба: диаметр D" },
					{ "Pipe.Thickness", "Труба: толщина t" },
					{ "Pipe.Length", "Труба: длина L" },
					{ "Plate.Length", "Лист: длина L" },
					{ "Plate.Width", "Лист: ширина W" },
					{ "Plate.Thickness", "Лист: толщина t" },
					{ "PolygonPlate.Thickness", "Контурный лист: толщина t" },
					{ "PolygonPlate.BlankLength", "Заготовка контурного листа: размер по X" },
					{ "PolygonPlate.BlankWidth", "Заготовка контурного листа: размер по Y" },
					{ "CurvedPlate.InnerRadius", "Кривой лист: радиус Rвн" },
					{ "CurvedPlate.Thickness", "Кривой лист: толщина t" },
					{ "CurvedPlate.Length", "Кривой лист: длина L" },
					{ "CurvedPlate.AngleDeg", "Кривой лист: угол, град" },
					{ "IBeam.Length", "Двутавр: длина L" },
					{ "Rebar.Diameter", "Арматура: диаметр d" },
					{ "EndCuts.Start.AngleXDeg", "Начало: угол торца в XZ" },
					{ "EndCuts.Start.AngleYDeg", "Начало: угол торца в YZ" },
					{ "EndCuts.Start.OffsetMm", "Начало: отступ подрезки" },
					{ "EndCuts.End.AngleXDeg", "Конец: угол торца в XZ" },
					{ "EndCuts.End.AngleYDeg", "Конец: угол торца в YZ" },
					{ "EndCuts.End.OffsetMm", "Конец: отступ подрезки" }
				};
				foreach (int item in from i in (from c in mark.Parts.Where((PartDefinition p) => p.Kind == PartKind.PolygonPlate).SelectMany((PartDefinition p) => p.PolygonPlate.Corners ?? new List<PlateCorner>())
						select c.VertexIndex).Distinct()
					orderby i
					select i)
				{
					dictionary.Add(PlateCorners.BindingProperty(item), "Контурный лист: размер обработки вершины " + (item + 1));
				}
				foreach (BeamFlangeNotch item2 in from c in mark.Parts.SelectMany((PartDefinition p) => p.FlangeNotches ?? new List<BeamFlangeNotch>())
					group c by c.Id into g
					select g.First())
				{
					string[] array = new string[3] { "Length", "Width", "Offset" };
					foreach (string text in array)
					{
						dictionary.Add(BeamFlangeNotches.BindingPrefix(item2.Id) + text, "Вырез " + item2.Id.ToString("N").Substring(0, 6) + ": " + text);
					}
				}
				f.Choice("Свойство", "prop", dictionary, "Plate.Length");
				f.TextField("Формула", "formula", "L");
				f.ValidateFields = delegate
				{
					if (string.IsNullOrWhiteSpace(f.Get("formula")))
					{
						throw new InvalidOperationException("Введите формулу.");
					}
				};
				if (f.ShowDialog() == DialogResult.OK)
				{
					ReadParamsFromGrid();
					mark.Bindings.Add(new PartBinding
					{
						PartId = Guid.Parse(f.Get("part")),
						Property = f.Get("prop"),
						Formula = f.Get("formula").Trim()
					});
					LoadGrids();
				}
			}
			finally
			{
				if (f != null)
				{
					((IDisposable)f).Dispose();
				}
			}
		}

		private TabPage BuildContoursTab()
		{
			TabPage obj = new TabPage("Контуры листов")
			{
				Padding = new Padding(4)
			};
			FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel
			{
				Dock = DockStyle.Top,
				AutoSize = true
			};
			Button button = new Button
			{
				Text = "+ Формулы контура",
				AutoSize = true
			};
			Button button2 = new Button
			{
				Text = "Изменить",
				AutoSize = true
			};
			Button button3 = new Button
			{
				Text = "Удалить привязку",
				AutoSize = true
			};
			button.Click += delegate
			{
				EditSafely(delegate
				{
					EditContour(add: true);
				});
			};
			button2.Click += delegate
			{
				EditSafely(delegate
				{
					EditContour(add: false);
				});
			};
			contoursGrid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e)
			{
				if (e.RowIndex >= 0)
				{
					EditSafely(delegate
					{
						EditContour(add: false);
					});
				}
			};
			button3.Click += delegate
			{
				EditSafely(delegate
				{
					if (contoursGrid.CurrentRow != null)
					{
						ReadParamsFromGrid();
						Guid id = (Guid)contoursGrid.CurrentRow.Tag;
						mark.PolygonBindings.RemoveAll((PolygonBinding b) => b.PartId == id);
						LoadGrids();
					}
				});
			};
			flowLayoutPanel.Controls.Add(button);
			flowLayoutPanel.Controls.Add(button2);
			flowLayoutPanel.Controls.Add(button3);
			contoursGrid.ReadOnly = true;
			contoursGrid.Columns.Add("Part", "Контурный лист");
			contoursGrid.Columns.Add("Vertices", "Вершин с формулами");
			contoursGrid.Columns.Add("Holes", "Круглых отверстий с формулами");
			Label value = new Label
			{
				Dock = DockStyle.Bottom,
				Height = 48,
				Padding = new Padding(6),
				Text = "Сначала создайте лист командой NAPOLYPLATE. Формулы задают его внешний контур в локальных X/Y.\nУдаление привязки оставляет последний применённый контур. Изменения сохраняются кнопкой «Применить и перестроить»."
			};
			obj.Controls.Add(contoursGrid);
			obj.Controls.Add(flowLayoutPanel);
			obj.Controls.Add(value);
			return obj;
		}

		private void EditContour(bool add)
		{
			ReadParamsFromGrid();
			Guid partId;
			if (add)
			{
				Dictionary<string, string> dictionary = mark.Parts.Where((PartDefinition p) => p.Kind == PartKind.PolygonPlate && !mark.PolygonBindings.Any((PolygonBinding b) => b.PartId == p.Id)).ToDictionary((PartDefinition p) => p.Id.ToString(), (PartDefinition p) => "Поз. " + p.Position + " — " + p.Name);
				if (dictionary.Count == 0)
				{
					throw new InvalidOperationException("Нет контурных листов без привязки. Создайте NAPOLYPLATE или выберите существующую привязку и нажмите «Изменить».");
				}
				using (Fields fields = new Fields("Лист для формул контура"))
				{
					fields.Choice("Контурный лист", "part", dictionary, dictionary.Keys.First());
					if (fields.ShowDialog(this) != DialogResult.OK)
					{
						return;
					}
					partId = Guid.Parse(fields.Get("part"));
				}
			}
			else
			{
				if (contoursGrid.CurrentRow == null)
				{
					return;
				}
				partId = (Guid)contoursGrid.CurrentRow.Tag;
			}
			using (PolygonFormulaDialog polygonFormulaDialog = new PolygonFormulaDialog(mark, partId))
			{
				if (polygonFormulaDialog.ShowDialog(this) == DialogResult.OK)
				{
					mark.PolygonBindings.RemoveAll((PolygonBinding b) => b.PartId == partId);
					mark.PolygonBindings.Add(polygonFormulaDialog.Binding);
					LoadGrids();
				}
			}
		}

		private TabPage BuildRebarTab()
		{
			TabPage obj = new TabPage("Оси стержней")
			{
				Padding = new Padding(4)
			};
			FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel
			{
				Dock = DockStyle.Top,
				AutoSize = true
			};
			Button button = new Button
			{
				Text = "+ Формулы оси",
				AutoSize = true
			};
			Button button2 = new Button
			{
				Text = "Изменить",
				AutoSize = true
			};
			Button button3 = new Button
			{
				Text = "Удалить привязку",
				AutoSize = true
			};
			button.Click += delegate
			{
				EditSafely(delegate
				{
					EditRebarPath(add: true);
				});
			};
			button2.Click += delegate
			{
				EditSafely(delegate
				{
					EditRebarPath(add: false);
				});
			};
			rebarGrid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e)
			{
				if (e.RowIndex >= 0)
				{
					EditSafely(delegate
					{
						EditRebarPath(add: false);
					});
				}
			};
			button3.Click += delegate
			{
				EditSafely(delegate
				{
					if (rebarGrid.CurrentRow != null)
					{
						ReadParamsFromGrid();
						Guid id = (Guid)rebarGrid.CurrentRow.Tag;
						mark.RebarBindings.RemoveAll((RebarPathBinding b) => b.PartId == id);
						LoadGrids();
					}
				});
			};
			flowLayoutPanel.Controls.Add(button);
			flowLayoutPanel.Controls.Add(button2);
			flowLayoutPanel.Controls.Add(button3);
			rebarGrid.ReadOnly = true;
			rebarGrid.Columns.Add("Part", "Стержень");
			rebarGrid.Columns.Add("Points", "Точек");
			rebarGrid.Columns.Add("Bends", "Гибов");
			rebarGrid.Columns.Add("Rule", "Проверка оправки");
			Label value = new Label
			{
				Dock = DockStyle.Bottom,
				Height = 48,
				Padding = new Padding(6),
				Text = "Сначала NAREBAR: задайте нужное число точек. Формулы задают локальную ось и диаметры оправок.\nОтмена ничего не записывает. Удаление привязки оставляет последнюю применённую ось и радиусы."
			};
			obj.Controls.Add(rebarGrid);
			obj.Controls.Add(flowLayoutPanel);
			obj.Controls.Add(value);
			return obj;
		}

		private void EditRebarPath(bool add)
		{
			ReadParamsFromGrid();
			Guid partId;
			if (add)
			{
				Dictionary<string, string> dictionary = mark.Parts.Where((PartDefinition p) => p.Kind == PartKind.Rebar && !mark.RebarBindings.Any((RebarPathBinding b) => b.PartId == p.Id)).ToDictionary((PartDefinition p) => p.Id.ToString(), (PartDefinition p) => "Поз. " + p.Position + " — " + p.Name);
				if (dictionary.Count == 0)
				{
					throw new InvalidOperationException("Нет стержней без привязки. Создайте NAREBAR или измените существующую привязку.");
				}
				using (Fields fields = new Fields("Стержень для формул оси"))
				{
					fields.Choice("Стержень", "part", dictionary, dictionary.Keys.First());
					if (fields.ShowDialog(this) != DialogResult.OK)
					{
						return;
					}
					partId = Guid.Parse(fields.Get("part"));
				}
			}
			else
			{
				if (rebarGrid.CurrentRow == null)
				{
					return;
				}
				partId = (Guid)rebarGrid.CurrentRow.Tag;
			}
			using (RebarPathDialog rebarPathDialog = new RebarPathDialog(mark, partId))
			{
				if (rebarPathDialog.ShowDialog(this) == DialogResult.OK)
				{
					mark.RebarBindings.RemoveAll((RebarPathBinding b) => b.PartId == partId);
					mark.RebarBindings.Add(rebarPathDialog.Binding);
					LoadGrids();
				}
			}
		}

		private TabPage BuildRulesTab()
		{
			TabPage obj = new TabPage("Положение, 3D-углы и массивы")
			{
				Padding = new Padding(4)
			};
			FlowLayoutPanel flowLayoutPanel = new FlowLayoutPanel
			{
				Dock = DockStyle.Top,
				AutoSize = true
			};
			Button button = new Button
			{
				Text = "+ Правило / массив",
				AutoSize = true
			};
			Button button2 = new Button
			{
				Text = "Изменить",
				AutoSize = true
			};
			Button button3 = new Button
			{
				Text = "Объединить в сетку",
				AutoSize = true
			};
			Button button4 = new Button
			{
				Text = "Удалить",
				AutoSize = true
			};
			button.Click += delegate
			{
				EditSafely(delegate
				{
					EditPlacementRule(add: true);
				});
			};
			button2.Click += delegate
			{
				EditSafely(delegate
				{
					EditPlacementRule(add: false);
				});
			};
			rulesGrid.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e)
			{
				if (e.RowIndex >= 0)
				{
					EditSafely(delegate
					{
						EditPlacementRule(add: false);
					});
				}
			};
			button3.Click += delegate
			{
				EditSafely(delegate
				{
					if (rulesGrid.CurrentRow != null)
					{
						ReadParamsFromGrid();
						PlacementArrays.ConvertToGrid(mark, (Guid)rulesGrid.CurrentRow.Tag);
						LoadGrids();
					}
				});
			};
			button4.Click += delegate
			{
				EditSafely(delegate
				{
					if (rulesGrid.CurrentRow != null)
					{
						ReadParamsFromGrid();
						Guid id = (Guid)rulesGrid.CurrentRow.Tag;
						if (!PlacementArrays.IsArray(mark.PlacementRules.Single((PlacementRule x) => x.Id == id).Kind) || MessageBox.Show(this, "Удалить массив и его копии? Исходный элемент останется. Зависимые массивы на копиях также будут удалены.", "Удаление массива", MessageBoxButtons.OKCancel) == DialogResult.OK)
						{
							PlacementArrays.Remove(mark, id);
							LoadGrids();
						}
					}
				});
			};
			flowLayoutPanel.Controls.Add(button);
			flowLayoutPanel.Controls.Add(button2);
			flowLayoutPanel.Controls.Add(button3);
			flowLayoutPanel.Controls.Add(button4);
			rulesGrid.ReadOnly = true;
			rulesGrid.Columns.Add("Kind", "Правило");
			rulesGrid.Columns.Add("Target", "Деталь");
			rulesGrid.Columns.Add("XYZ", "Смещение / шаг (X, Y, Z)");
			rulesGrid.Columns.Add("Rot", "3D-углы (Rx, Ry, Rz)");
			rulesGrid.Columns.Add("Count", "Кол-во X × Y");
			rulesGrid.Columns.Add("Support", "Опора / поверхность");
			obj.Controls.Add(rulesGrid);
			obj.Controls.Add(flowLayoutPanel);
			return obj;
		}

		private void EditPlacementRule(bool add)
		{
			if (mark.Instances.Count == 0)
			{
				MessageBox.Show("В марке нет деталей.");
				return;
			}
			ReadParamsFromGrid();
			if (!add && rulesGrid.CurrentRow == null)
			{
				return;
			}
			PlacementRule old = (add ? null : mark.PlacementRules.Single((PlacementRule r) => r.Id == (Guid)rulesGrid.CurrentRow.Tag));
			PlacementRule candidate = ((old == null) ? new PlacementRule
			{
				TargetInstanceId = mark.Instances[0].Id
			} : ModelJson.Copy(old));
			Fields f = new Fields(add ? "Новое правило положения / массива" : "Изменение правила положения / массива");
			try
			{
				f.Choice("Тип правила", "kind", RuleNames, candidate.Kind.ToString());
				Dictionary<string, string> dictionary = mark.Instances.ToDictionary((PartInstance i) => i.Id.ToString(), delegate(PartInstance i)
				{
					PartDefinition partDefinition2 = mark.Parts.FirstOrDefault((PartDefinition x) => x.Id == i.PartId);
					return ((partDefinition2 == null) ? "?" : partDefinition2.Name) + " [" + i.Id.ToString("N").Substring(0, 6) + "]";
				});
				f.Choice("Целевой экземпляр", "target", dictionary, candidate.TargetInstanceId.ToString());
				Dictionary<string, string> dictionary2 = new Dictionary<string, string> { 
				{
					Guid.Empty.ToString(),
					"(Мировая СК — без опоры)"
				} };
				foreach (KeyValuePair<string, string> item in dictionary)
				{
					dictionary2[item.Key] = item.Value;
				}
				f.Choice("Опорный экземпляр", "ref", dictionary2, candidate.ReferenceInstanceId.ToString());
				f.TextField("X / шаг X / касательная поверхности", "x", candidate.ExprX);
				f.TextField("Y / шаг Y / касательная поверхности", "y", candidate.ExprY);
				f.TextField("Z / шаг Z / нормаль поверхности", "z", candidate.ExprZ);
				f.TextField("Угол вокруг X (Rx), град", "rx", candidate.ExprRotXDeg);
				f.TextField("Угол вокруг Y (Ry), град", "ry", candidate.ExprRotYDeg);
				f.TextField("Угол вокруг Z (Rz), град", "rz", candidate.ExprRotZDeg);
				f.TextField("Дополнительный угол Z (старые правила)", "angle", candidate.ExprAngleDeg);
				f.TextField("Количество / столбцов X (включая исходный)", "cnt", candidate.ExprCount);
				f.TextField("Рядов Y (прямоугольная сетка)", "ny", candidate.ExprCountY);
                f.TextField("Исключения с 1: места 1;5 или сетка 1:1;3:2", "excluded", ArrayExclusions.Format(candidate));
				Action action = delegate
				{
					bool flag = f.Get("kind") == "RectangularArray";
					bool flag2 = flag || f.Get("kind") == "LinearArray" || f.Get("kind") == "CircularArray";
					f.EnabledField("ny", flag);
					f.EnabledField("cnt", flag2);
                    f.EnabledField("excluded", flag2);
					f.EnabledField("z", !flag);
					f.EnabledField("rx", !flag2);
					f.EnabledField("ry", !flag2);
					f.EnabledField("rz", !flag2 || f.Get("kind") == "CircularArray");
					f.EnabledField("angle", !flag2 || f.Get("kind") == "CircularArray");
				};
				f.Changed("kind", action);
				action();
				Action readFields = delegate
				{
					candidate.Kind = (PlacementRuleKind)Enum.Parse(typeof(PlacementRuleKind), f.Get("kind"));
					if (old != null && PlacementArrays.IsArray(old.Kind) && !PlacementArrays.IsArray(candidate.Kind) && old.GeneratedInstanceIds.Count > 0)
					{
						throw new InvalidOperationException("Для замены массива правилом положения сначала удалите массив: его копии будут удалены, исходный элемент сохранится.");
					}
					candidate.TargetInstanceId = Guid.Parse(f.Get("target"));
					candidate.ReferenceInstanceId = Guid.Parse(f.Get("ref"));
					candidate.ExprX = f.Get("x").Trim();
					candidate.ExprY = f.Get("y").Trim();
					candidate.ExprZ = ((candidate.Kind == PlacementRuleKind.RectangularArray) ? "0" : f.Get("z").Trim());
					candidate.ExprRotXDeg = f.Get("rx").Trim();
					candidate.ExprRotYDeg = f.Get("ry").Trim();
					candidate.ExprRotZDeg = f.Get("rz").Trim();
					candidate.ExprAngleDeg = f.Get("angle").Trim();
					candidate.ExprCount = f.Get("cnt").Trim();
					candidate.ExprCountY = f.Get("ny").Trim();
                    candidate.ExcludedCells=PlacementArrays.IsArray(candidate.Kind)?ArrayExclusions.Parse(f.Get("excluded"),candidate.Kind==PlacementRuleKind.RectangularArray):new List<ArrayCell>();
					if (old != null && old.Kind == PlacementRuleKind.RectangularArray && candidate.Kind != old.Kind)
					{
						candidate.GridColumns = 0;
					}
				};
				f.ValidateFields = delegate
				{
					readFields();
					if (candidate.Kind != PlacementRuleKind.OnSupportFace)
					{
						AssemblyMark assemblyMark2 = ModelJson.Copy(mark);
						assemblyMark2.PlacementRules.RemoveAll((PlacementRule r) => r.Id == candidate.Id);
						assemblyMark2.PlacementRules.Add(ModelJson.Copy(candidate));
						ParametricEngine.Solve(assemblyMark2);
					}
				};
				if (f.ShowDialog(this) != DialogResult.OK)
				{
					return;
				}
				if (candidate.Kind == PlacementRuleKind.OnSupportFace)
				{
					PartInstance refInstance = mark.Instances.FirstOrDefault((PartInstance i) => i.Id == candidate.ReferenceInstanceId);
					if (refInstance == null || refInstance.Id == candidate.TargetInstanceId)
					{
						throw new InvalidOperationException("Выберите другую опорную деталь вместо мировой СК.");
					}
					PartDefinition partDefinition = mark.Parts.Single((PartDefinition p) => p.Id == refInstance.PartId);
					Dictionary<string, string> dictionary3 = SupportFaceOptions.For(partDefinition);
					using (Fields fields = new Fields("Опорная поверхность — " + partDefinition.Name))
					{
						fields.Choice("Именованная плоскость (локальные оси)", "face", dictionary3, dictionary3.ContainsKey(candidate.SupportFace.ToString()) ? candidate.SupportFace.ToString() : dictionary3.Keys.First());
						if (fields.ShowDialog(this) != DialogResult.OK)
						{
							return;
						}
						candidate.SupportFace = (PlateFace)Enum.Parse(typeof(PlateFace), fields.Get("face"));
					}
				}
				AssemblyMark assemblyMark = ModelJson.Copy(mark);
				assemblyMark.PlacementRules.RemoveAll((PlacementRule r) => r.Id == candidate.Id);
				assemblyMark.PlacementRules.Add(ModelJson.Copy(candidate));
				ParametricEngine.Solve(assemblyMark);
				if (add)
				{
					mark.PlacementRules.Add(candidate);
				}
				else
				{
					mark.PlacementRules[mark.PlacementRules.FindIndex((PlacementRule r) => r.Id == candidate.Id)] = candidate;
				}
				LoadGrids();
			}
			finally
			{
				if (f != null)
				{
					((IDisposable)f).Dispose();
				}
			}
		}

		private void LoadGrids()
		{
			paramsGrid.SuspendLayout();
			bindingsGrid.SuspendLayout();
			rulesGrid.SuspendLayout();
			contoursGrid.SuspendLayout();
			rebarGrid.SuspendLayout();
			try
			{
				Diagnostics.Step("Параметры: таблица параметров");
				LoadParameters();
				Diagnostics.Step("Параметры: таблица привязок");
				bindingsGrid.Rows.Clear();
				foreach (PartBinding b in mark.Bindings)
				{
					PartDefinition partDefinition = mark.Parts.FirstOrDefault((PartDefinition p) => p.Id == b.PartId);
					bindingsGrid.Rows.Add((partDefinition == null) ? "?" : partDefinition.Name, b.Property, b.Formula);
				}
				contoursGrid.Rows.Clear();
				foreach (PolygonBinding binding in mark.PolygonBindings)
				{
					PartDefinition partDefinition2 = mark.Parts.FirstOrDefault((PartDefinition p) => p.Id == binding.PartId);
					int index = contoursGrid.Rows.Add((partDefinition2 == null) ? "Отсутствующая деталь" : ("Поз. " + partDefinition2.Position + " — " + partDefinition2.Name), binding.Outer?.Count ?? 0, binding.RoundHoles?.Count ?? 0);
					contoursGrid.Rows[index].Tag = binding.PartId;
				}
				rebarGrid.Rows.Clear();
				foreach (RebarPathBinding binding2 in mark.RebarBindings)
				{
					PartDefinition partDefinition3 = mark.Parts.FirstOrDefault((PartDefinition p) => p.Id == binding2.PartId);
					int index2 = rebarGrid.Rows.Add((partDefinition3 == null) ? "Отсутствующий стержень" : ("Поз. " + partDefinition3.Position + " — " + partDefinition3.Name), binding2.Points?.Count ?? 0, binding2.MandrelDiameters?.Count ?? 0, (binding2.Profile == RebarBendProfile.Smooth) ? "СП 63: гладкий" : "СП 63: периодический");
					rebarGrid.Rows[index2].Tag = binding2.PartId;
				}
				Diagnostics.Step("Параметры: таблица размещения");
				rulesGrid.Rows.Clear();
				foreach (PlacementRule r in mark.PlacementRules)
				{
					PartInstance inst = mark.Instances.FirstOrDefault((PartInstance i) => i.Id == r.TargetInstanceId);
					PartDefinition partDefinition4 = ((inst == null) ? null : mark.Parts.FirstOrDefault((PartDefinition p) => p.Id == inst.PartId));
					string text = ((string.IsNullOrWhiteSpace(r.ExprRotZDeg) || r.ExprRotZDeg == "0") ? r.ExprAngleDeg : r.ExprRotZDeg);
					PartInstance supportInstance = mark.Instances.FirstOrDefault((PartInstance i) => i.Id == r.ReferenceInstanceId);
					PartDefinition partDefinition5 = ((supportInstance == null) ? null : mark.Parts.FirstOrDefault((PartDefinition p) => p.Id == supportInstance.PartId));
					string text2 = ((partDefinition5 == null) ? "Мировая СК" : partDefinition5.Name);
					if (r.Kind == PlacementRuleKind.OnSupportFace)
					{
						text2 = text2 + " / " + SupportFaceOptions.Label(r.SupportFace);
					}
					int index3 = rulesGrid.Rows.Add(RuleNames[r.Kind.ToString()], ((partDefinition4 == null) ? "?" : partDefinition4.Name) + " [" + r.TargetInstanceId.ToString("N").Substring(0, 6) + "]", (r.ExprX ?? "0") + ", " + (r.ExprY ?? "0") + ", " + (r.ExprZ ?? "0"), (r.ExprRotXDeg ?? "0") + ", " + (r.ExprRotYDeg ?? "0") + ", " + (text ?? "0"), (r.Kind == PlacementRuleKind.RectangularArray) ? (r.ExprCount + " × " + r.ExprCountY) : (PlacementArrays.IsArray(r.Kind) ? r.ExprCount : "—"), text2);
					rulesGrid.Rows[index3].Tag = r.Id;
				}
			}
			finally
			{
				rebarGrid.ResumeLayout(performLayout: false);
				contoursGrid.ResumeLayout(performLayout: false);
				rulesGrid.ResumeLayout(performLayout: false);
				bindingsGrid.ResumeLayout(performLayout: false);
				paramsGrid.ResumeLayout(performLayout: false);
			}
		}

		private void ReadParamsFromGrid()
		{
			paramsGrid.EndEdit();
			List<MarkParameter> list = new List<MarkParameter>();
			foreach (DataGridViewRow item in (IEnumerable)paramsGrid.Rows)
			{
				string text = (Convert.ToString(item.Cells[0].Value) ?? "").Trim();
				if (string.IsNullOrWhiteSpace(text))
				{
					throw new InvalidOperationException("Введите имя параметра.");
				}
				if (!double.TryParse((Convert.ToString(item.Cells[2].Value) ?? "0").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var result) || double.IsNaN(result) || double.IsInfinity(result))
				{
					throw new InvalidOperationException("Неверное число для параметра " + text);
				}
				list.Add(new MarkParameter
				{
					Name = text,
					Label = (Convert.ToString(item.Cells[1].Value)?.Trim() ?? ""),
					Value = result,
					Formula = (Convert.ToString(item.Cells[3].Value)?.Trim() ?? ""),
					Unit = (Convert.ToString(item.Cells[4].Value)?.Trim() ?? "мм"),
					Group = (Convert.ToString(item.Cells[5].Value)?.Trim() ?? "")
				});
			}
			for (int i = 0; i < list.Count; i++)
			{
				MarkParameter obj = (MarkParameter)paramsGrid.Rows[i].Tag;
				MarkParameter markParameter = list[i];
				obj.Name = markParameter.Name;
				obj.Label = markParameter.Label;
				obj.Value = markParameter.Value;
				obj.Formula = markParameter.Formula;
				obj.Unit = markParameter.Unit;
				obj.Group = markParameter.Group;
			}
		}
	}
}
