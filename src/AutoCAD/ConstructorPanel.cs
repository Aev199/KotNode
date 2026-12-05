using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.ApplicationServices;
using KotNode.Core;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;

namespace KotNode.AutoCAD
{
    internal sealed class ConstructorPanel : UserControl
    {
        enum NodeKind { None, Root, Part, Instance, View, LegacyView, ManualView, AuxGroup }
        sealed class NodeTag
        {
            public NodeKind Kind;
            public string Key;
        }

        readonly Label markTitle;
        readonly Label statusLabel;
        readonly PaletteButton newMarkBannerButton;
        readonly TreeView tree;
        readonly PaletteButton selectButton;
        readonly PaletteButton deleteButton;
        readonly PaletteButton quickActionButton;
        readonly ToolTip tips=new ToolTip{AutoPopDelay=6000,InitialDelay=350,ReshowDelay=150,ShowAlways=true};
        readonly ContextMenuStrip treeMenu=new ContextMenuStrip();
        Document treeDocument;
        Guid treeMarkId;
        readonly ComboBox nodePicker=new ComboBox{Dock=DockStyle.Fill,DropDownStyle=ComboBoxStyle.DropDownList};
        bool loadingNodes;
        sealed class NodeChoice
        {
            internal Guid Id;internal string Label;
            public override string ToString()=>Label;
        }

        public ConstructorPanel()
        {
            AutoScaleMode=AutoScaleMode.Dpi;
            Font=new Font("Segoe UI",9f,FontStyle.Regular,GraphicsUnit.Point);
            Dock=DockStyle.Fill;
            BackColor=SystemColors.Control;
            Padding=new Padding(6);

            var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=5,Margin=new Padding(0)};
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // 0: Header + quick top actions
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // 2: Tree header label
            root.RowStyles.Add(new RowStyle(SizeType.Percent,100));  // 3: TreeView
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // 4: Selection context bar
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // 5: Status footer

            // --- 0. Header bar ---
            var headerPanel=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,AutoSize=true,Margin=new Padding(0,0,0,6)};
            headerPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            headerPanel.RowStyles.Add(new RowStyle(SizeType.Absolute,30));
            headerPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            headerPanel.RowStyles.Add(new RowStyle(SizeType.Absolute,26));
            tips.SetToolTip(nodePicker,"Активный узел: команды редактируют только его. Для выбора по графике — панель «Узлы».");
            nodePicker.SelectedIndexChanged+=(s,e)=>{
                if(!loadingNodes&&treeDocument==AcApp.DocumentManager.MdiActiveDocument&&nodePicker.SelectedItem is NodeChoice choice&&choice.Id!=treeMarkId)
                    Queue("NAACTIVATE "+choice.Id.ToString("D"));
            };
            headerPanel.Controls.Add(nodePicker,0,0);

            markTitle=new Label
            {
                Text="Марка не создана",
                Font=new Font("Segoe UI",9.5f,FontStyle.Bold,GraphicsUnit.Point),
                AutoSize=false,AutoEllipsis=true,Dock=DockStyle.Fill,
                Anchor=AnchorStyles.Left,
                Margin=new Padding(0,5,6,0)
            };
            headerPanel.Controls.Add(markTitle,0,2);

            var topButtons=new FlowLayoutPanel{AutoSize=true,WrapContents=true,FlowDirection=FlowDirection.LeftToRight,Margin=new Padding(0)};
            newMarkBannerButton=ActionButton("+ Узел","NANEW","Создать новый независимый узел в текущем DWG (NANEW)",26);
            var refreshBtn=ActionButton("Обновить","NAREFRESH","Обновить дерево состава и синхронизировать удаления (NAREFRESH)",26);
            topButtons.Controls.Add(newMarkBannerButton);
            topButtons.Controls.Add(refreshBtn);
            topButtons.Controls.Add(ActionButton("Панели","NAPANELS","Показать классические панели инструментов Knot (NAPANELS)",26));
            topButtons.Controls.Add(ActionButton("Инструменты","NACATALOG","Поиск всех команд Knot (NACATALOG)",26));
            headerPanel.Controls.Add(topButtons,0,1);
            root.Controls.Add(headerPanel,0,0);

            // --- 2. Tree caption ---
            var treeCaption=new Label
            {
                Text="Состав марки и виды",
                AccessibleDescription="Двойной клик — выбрать, правая кнопка — меню",
                ForeColor=SystemColors.GrayText,
                Font=new Font("Segoe UI",8.25f,FontStyle.Regular,GraphicsUnit.Point),
                AutoSize=true,
                Margin=new Padding(1,0,0,3)
            };
            tips.SetToolTip(treeCaption,"Двойной клик — выбрать, ПКМ — меню");
            root.Controls.Add(treeCaption,0,1);

            // --- 3. TreeView ---
            tree=new TreeView
            {
                Dock=DockStyle.Fill,
                HideSelection=false,
                ShowNodeToolTips=true,
                FullRowSelect=true,
                ItemHeight=20,
                BorderStyle=BorderStyle.FixedSingle,
                Margin=new Padding(0,0,0,6)
            };
            tree.NodeMouseDoubleClick+=(s,e)=>PickSelected();
            tree.AfterSelect+=(s,e)=>UpdateSelectionControls();
            tree.NodeMouseClick+=(s,e)=>{
                if(e.Button==MouseButtons.Right)
                {
                    tree.SelectedNode=e.Node;
                    ShowNodeContextMenu(e.Node,e.Location);
                }
            };
            root.Controls.Add(tree,0,2);

            // --- 4. Contextual bottom bar for selected tree item ---
            var selBar=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,AutoSize=true,Margin=new Padding(0,0,0,4)};
            selBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,34));
            selBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,34));
            selBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,32));

            selectButton=new PaletteButton{Text="Выбрать",Dock=DockStyle.Fill,Height=26,Margin=new Padding(0,0,3,0),Enabled=false,FlatStyle=FlatStyle.Standard};
            selectButton.Click+=(s,e)=>PickSelected();
            tips.SetToolTip(selectButton,"Выделить выбранный объект на чертеже (NASELECT)");

            quickActionButton=new PaletteButton{Text="Линии вида",Dock=DockStyle.Fill,Height=26,Margin=new Padding(2,0,2,0),Enabled=false,FlatStyle=FlatStyle.Standard};
            quickActionButton.Click+=(s,e)=>RunQuickAction();
            tips.SetToolTip(quickActionButton,"Быстрое действие для выбранного элемента дерева");

            deleteButton=new PaletteButton{Text="Удалить",Dock=DockStyle.Fill,Height=26,Margin=new Padding(3,0,0,0),Enabled=false,FlatStyle=FlatStyle.Standard};
            deleteButton.Click+=(s,e)=>DeleteSelected();
            tips.SetToolTip(deleteButton,"Удалить выбранную позицию, экземпляр или вид (NATREEDELETE)");

            selBar.Controls.Add(selectButton,0,0);
            selBar.Controls.Add(quickActionButton,1,0);
            selBar.Controls.Add(deleteButton,2,0);
            root.Controls.Add(selBar,0,3);

            // --- 5. Status footer ---
            statusLabel=new Label
            {
                Text="Откройте DWG и нажмите «Обновить»",
                AutoSize=true,
                Dock=DockStyle.Fill,
                ForeColor=SystemColors.ControlDarkDark,
                Font=new Font("Segoe UI",8.5f,FontStyle.Regular,GraphicsUnit.Point),
                Padding=new Padding(2,3,2,1)
            };
            root.Controls.Add(statusLabel,0,4);

            Controls.Add(root);
            KnotTheme.Surface(this);
        }

        protected override void Dispose(bool disposing)
        {
            if(disposing){tips.Dispose();treeMenu.Dispose();}
            base.Dispose(disposing);
        }

        void LoadNodeChoices(DrawingNodes nodes)
        {
            loadingNodes=true;
            try
            {
                nodePicker.Items.Clear();
                foreach(var n in nodes.Nodes)
                {
                    var item=new NodeChoice{Id=n.Id,Label=n.Code+" — "+n.Name};nodePicker.Items.Add(item);
                    if(n.Id==nodes.ActiveId)nodePicker.SelectedItem=item;
                }
                nodePicker.Enabled=nodes.Nodes.Count>0;
            }
            finally{loadingNodes=false;}
        }
        void SetNodeAvailability(Control parent,bool hasNode)
        {
            foreach(Control c in parent.Controls)
            {
                if(c.Tag is string command)
                {var tool=ToolCatalog.All.FirstOrDefault(t=>t.Command==command);if(tool!=null&&tool.RequiresNode)c.Enabled=hasNode;}
                SetNodeAvailability(c,hasNode);
            }
        }

        PaletteButton ActionButton(string text,string command,string tooltip,int height)
        {
            var b=new PaletteButton{Text=text,AutoSize=true,Height=height,Margin=new Padding(2,0,0,0),FlatStyle=FlatStyle.Standard};
            b.Tag=command;
            b.Click+=(s,e)=>Queue(command);
            tips.SetToolTip(b,tooltip);
            return b;
        }

        void ShowNodeContextMenu(TreeNode node,Point location)
        {
            treeMenu.Items.Clear();
            var tag=node?.Tag as NodeTag;
            if(tag==null||tag.Kind==NodeKind.None)return;
            if(tag.Kind==NodeKind.Root)
            {
                treeMenu.Items.Add("Обновить дерево (NAREFRESH)",null,(s,e)=>Queue("NAREFRESH"));
                treeMenu.Items.Add("Состав и масса (NAINFO)",null,(s,e)=>Queue("NAINFO"));
                treeMenu.Items.Add("Обновить все виды (NAUPDATEVIEWS)",null,(s,e)=>Queue("NAUPDATEVIEWS"));
            }
            else if(tag.Kind==NodeKind.Part||tag.Kind==NodeKind.Instance)
            {
                treeMenu.Items.Add("Выбрать на чертеже",null,(s,e)=>PickSelected());
                treeMenu.Items.Add("Свойства детали (NAEDIT)",null,(s,e)=>Queue("NAEDIT"));
                treeMenu.Items.Add("Подрезка торца (NATRIM)",null,(s,e)=>Queue("NATRIM"));
                treeMenu.Items.Add(new ToolStripSeparator());
                treeMenu.Items.Add("Удалить из марки",null,(s,e)=>DeleteSelected());
            }
            else if(tag.Kind==NodeKind.View||tag.Kind==NodeKind.LegacyView||tag.Kind==NodeKind.ManualView)
            {
                treeMenu.Items.Add("Выбрать на чертеже",null,(s,e)=>PickSelected());
                if(tag.Kind==NodeKind.View)
                {
                    treeMenu.Items.Add("Редактировать линии (NALINEEDIT)",null,(s,e)=>Queue("NALINEEDIT"));
                    treeMenu.Items.Add("Сбросить линии (NALINERESET)",null,(s,e)=>Queue("NALINERESET"));
                    treeMenu.Items.Add(new ToolStripSeparator());
                    treeMenu.Items.Add("Сварные швы (NAWELD)",null,(s,e)=>Queue("NAWELD"));
                    treeMenu.Items.Add("Сбросить швы (NAWELDRESET)",null,(s,e)=>Queue("NAWELDRESET"));
                    treeMenu.Items.Add(new ToolStripSeparator());
                    treeMenu.Items.Add("Обновить вид (NAUPDATEVIEW)",null,(s,e)=>Queue("NAUPDATEVIEW"));
                    treeMenu.Items.Add("Свойства вида (NAEDITVIEW)",null,(s,e)=>Queue("NAEDITVIEW"));
                }
                else if(tag.Kind==NodeKind.LegacyView)
                {
                    treeMenu.Items.Add("Перевести в новый формат (NAMIGRATEVIEW)",null,(s,e)=>Queue("NAMIGRATEVIEW"));
                }
                treeMenu.Items.Add(new ToolStripSeparator());
                treeMenu.Items.Add("Удалить представление",null,(s,e)=>DeleteSelected());
            }
            else if(tag.Kind==NodeKind.AuxGroup)
            {
                treeMenu.Items.Add("Выбрать на чертеже",null,(s,e)=>PickSelected());
            }
            if(treeMenu.Items.Count>0)treeMenu.Show(tree,location);
        }

        void UpdateSelectionControls()
        {
            var tag=tree.SelectedNode?.Tag as NodeTag;
            bool selectable=tag!=null&&tag.Kind!=NodeKind.None&&tag.Kind!=NodeKind.Root&&!string.IsNullOrEmpty(tag.Key);
            bool deletable=tag!=null&&(tag.Kind==NodeKind.Part||tag.Kind==NodeKind.Instance||tag.Kind==NodeKind.View||tag.Kind==NodeKind.LegacyView||tag.Kind==NodeKind.ManualView);
            selectButton.Enabled=selectable;
            deleteButton.Enabled=deletable;
            if(tag!=null&&tag.Kind==NodeKind.View)
            {
                quickActionButton.Text="Линии вида";
                quickActionButton.Enabled=true;
            }
            else if(tag!=null&&tag.Kind==NodeKind.LegacyView)
            {
                quickActionButton.Text="Перевести вид";
                quickActionButton.Enabled=true;
            }
            else if(tag!=null&&(tag.Kind==NodeKind.Part||tag.Kind==NodeKind.Instance))
            {
                quickActionButton.Text="Свойства";
                quickActionButton.Enabled=true;
            }
            else
            {
                quickActionButton.Text="Линии вида";
                quickActionButton.Enabled=false;
            }
        }

        void RunQuickAction()
        {
            var tag=tree.SelectedNode?.Tag as NodeTag;
            if(tag==null)return;
            if(tag.Kind==NodeKind.View)Queue("NALINEEDIT");
            else if(tag.Kind==NodeKind.LegacyView)Queue("NAMIGRATEVIEW");
            else if(tag.Kind==NodeKind.Part||tag.Kind==NodeKind.Instance)Queue("NAEDIT");
        }

        void PickSelected()
        {
            if(treeDocument!=AcApp.DocumentManager.MdiActiveDocument){Queue("NAREFRESH");return;}
            var tag=tree.SelectedNode?.Tag as NodeTag;
            if(tag!=null&&!string.IsNullOrEmpty(tag.Key)&&tag.Kind!=NodeKind.Root)
                Queue("NASELECT "+tag.Key);
        }

        void DeleteSelected()
        {
            if(treeDocument!=AcApp.DocumentManager.MdiActiveDocument){Queue("NAREFRESH");return;}
            var tag=tree.SelectedNode?.Tag as NodeTag;
            if(tag!=null&&!string.IsNullOrEmpty(tag.Key)&&Guid.TryParse(tag.Key,out _))
                Queue("NATREEDELETE "+tag.Key);
        }

        internal static void Queue(string command)
        {
            if((command=="NAE2ETEST"||command=="NAE2ERELOAD")&&MessageBox.Show("Диагностическая команда создаёт тестовую геометрию или открывает тестовый DWG. Продолжить?","Диагностика",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return;
            PaletteCommands.Queue(command);
        }

        internal void ClearTree(string status)
        {
            tree.Nodes.Clear();
            treeDocument=null;treeMarkId=Guid.Empty;
            LoadNodeChoices(new DrawingNodes());SetNodeAvailability(this,false);
            markTitle.Text="Документ не синхронизирован";
            newMarkBannerButton.Visible=true;
            statusLabel.Text=status;
            statusLabel.ForeColor=SystemColors.ControlDarkDark;
            UpdateSelectionControls();
        }

        internal void RefreshTree(Document doc)
        {
            try
            {
                tree.BeginUpdate();
                var previousMark=treeMarkId;
                var prevTag=treeDocument==doc?tree.SelectedNode?.Tag as NodeTag:null;
                string previous=prevTag?.Key;
                tree.Nodes.Clear();
                treeDocument=doc;
                using(var tr=doc.Database.TransactionManager.StartTransaction())
                {
                    var nodes=AssemblyDrawing.LoadNodes(doc.Database,tr);LoadNodeChoices(nodes);
                    var m=nodes.Active();treeMarkId=m?.Id??Guid.Empty;
                    SetNodeAvailability(this,m!=null);
                    if(previousMark!=treeMarkId)previous=null;
                    if(m==null)
                    {
                        markTitle.Text="В DWG нет узлов";
                        newMarkBannerButton.Visible=true;
                        statusLabel.Text="Вставьте семейство или создайте пустой узел на панели «Узлы».";
                        statusLabel.ForeColor=SystemColors.ControlDarkDark;
                        UpdateSelectionControls();
                        return;
                    }
                    AssemblyDrawing.Synchronize(doc.Database,tr,m);
                    markTitle.Text="Активный: "+m.Code+" — "+m.Name;
                    newMarkBannerButton.Visible=true;
                    var root=tree.Nodes.Add(m.Code+" — "+m.Name);
                    root.Tag=new NodeTag{Kind=NodeKind.Root};
                    TreeNode selected=null;
                    var excluded=ArrayExclusions.ExcludedIds(m);
                    foreach(var part in m.Parts)
                    {
                        var instances=m.Instances.Where(i=>i.PartId==part.Id).ToList();
                        var key=part.Id.ToString("D");
                        var node=root.Nodes.Add((part.IncludeInSpec?"Поз. "+part.Position+" • ":"[Справ.] ")+part.Name+" × "+instances.Count(i=>!excluded.Contains(i.Id)));
                        node.Tag=new NodeTag{Kind=NodeKind.Part,Key=key};
                        node.ToolTipText=instances.Count>0&&instances.All(i=>i.Inactive)?"Прокладка не требуется для текущих профилей.":
                            part.Material+" | "+part.UnitMassKg().ToString("0.###")+" кг/шт.";
                        if(key==previous)selected=node;
                        for(int i=0;i<instances.Count;i++)
                        {
                            var instKey=instances[i].Id.ToString("D");
                            var child=node.Nodes.Add("Экземпляр "+(i+1)+(instances[i].Inactive?" [не требуется]":
                                excluded.Contains(instances[i].Id)?" [исключён из массива]":""));
                            child.Tag=new NodeTag{Kind=NodeKind.Instance,Key=instKey};
                            if(instKey==previous)selected=child;
                        }
                    }
                    var views=AssemblyViews.Find(doc.Database,tr,m);
                    int staleCount=0,unmatchedCount=0;
                    if(views.Count>0)
                    {
                        var branch=root.Nodes.Add("Виды и разрезы ("+views.Count+")");
                        branch.Tag=new NodeTag{Kind=NodeKind.None};
                        var hash=AssemblyViews.Signature(m);
                        foreach(var view in views)
                        {
                            var stale=AssemblyViews.IsStale(view.Data,hash);
                            if(stale)staleCount++;
                            unmatchedCount+=view.Data.UnmatchedLineOverrides+view.Data.UnmatchedWelds+view.Data.UnmatchedAnnotations;
                            bool legacy=!view.Data.ManualSnapshot&&string.IsNullOrEmpty(view.Data.GeneratedChildHandle);
                            int overrideCount=view.Data.LineOverrides?.Count??0;
                            int weldCount=view.Data.Welds?.Count??0;
                            var label=(view.Data.FullCut?"Разрез: ":view.Data.IsSection?"Сечение: ":"Вид: ")+view.Data.Name
                                +(view.Data.ManualSnapshot?" [FLATSHOT]":legacy?" [старый формат]":"")
                                +(overrideCount>0?" [правок: "+overrideCount+"]":"")
                                +((view.Data.AnnotationRules?.Count??0)>0?" [правил: "+view.Data.AnnotationRules.Count+"]":"")
                                +(weldCount>0?" [швов: "+weldCount+"]":"")
                                +(stale?" [обновить]":"")
                                +(view.Data.UnmatchedLineOverrides+view.Data.UnmatchedWelds+view.Data.UnmatchedAnnotations>0?" [неприменённых: "+(view.Data.UnmatchedLineOverrides+view.Data.UnmatchedWelds+view.Data.UnmatchedAnnotations)+"]":"");
                            var key=view.Data.Id.ToString("D");
                            var node=branch.Nodes.Add(label);
                            node.Tag=new NodeTag{Kind=view.Data.ManualSnapshot?NodeKind.ManualView:legacy?NodeKind.LegacyView:NodeKind.View,Key=key};
                            node.ToolTipText=(stale?"Требуется перестроение. ":"Актуально. ")+"Масштаб 1:"+(view.Data.AnnotationScale>0?view.Data.AnnotationScale:20);
                            int errors=view.Data.UnmatchedLineOverrides+view.Data.UnmatchedWelds+view.Data.UnmatchedAnnotations;
                            if(errors>0||view.Data.WeldsWithoutProjection>0||view.Data.LineOverridesWithoutProjection>0||view.Data.InactiveLineSegments>0)
                            {
                                var diagnostic=node.Nodes.Add("Диагностика");
                                diagnostic.Tag=new NodeTag{Kind=NodeKind.None};
                                Action<string> detail=message=>{
                                    var item=diagnostic.Nodes.Add(message);item.ToolTipText=message;item.Tag=new NodeTag{Kind=NodeKind.None};
                                };
                                detail("Правки линий: "+view.Data.UnmatchedLineOverrides);
                                if(view.Data.LineOverridesWithoutProjection>0)detail("Правки совпадающих проекций (не ошибка): "+view.Data.LineOverridesWithoutProjection);
                                if(view.Data.InactiveLineSegments>0)detail("Правки сегментов, ожидающие исходного состояния (не ошибка): "+view.Data.InactiveLineSegments);
                                detail("Изображения швов: "+view.Data.UnmatchedWelds);
                                detail("Привязки и правила оформления: "+view.Data.UnmatchedAnnotations);
                                if(view.Data.WeldsWithoutProjection>0)detail("Швы без продольной проекции (не ошибка): "+view.Data.WeldsWithoutProjection);
                                foreach(var message in view.Data.RebuildIssues??new List<string>())detail(message);
                            }
                            if(stale||view.Data.UnmatchedLineOverrides>0||view.Data.UnmatchedWelds>0||view.Data.UnmatchedAnnotations>0)node.ForeColor=Color.DarkRed;
                            if(key==previous)selected=node;
                        }
                        branch.Expand();
                    }
                    var groups=AssemblyDrawing.AuxiliaryGroups(doc.Database,tr,m);
                    if(groups.Count>0)
                    {
                        var aux=root.Nodes.Add("Вспомогательные чертежи ("+groups.Count+")");
                        aux.Tag=new NodeTag{Kind=NodeKind.None};
                        for(int i=0;i<groups.Count;i++)
                        {
                            var key=groups[i].Item1;
                            var node=aux.Nodes.Add("Чертёж "+(i+1)+" • "+groups[i].Item2.Length+" объектов");
                            node.Tag=new NodeTag{Kind=NodeKind.AuxGroup,Key=key};
                            if(key==previous)selected=node;
                        }
                    }
                    root.Expand();
                    if(selected!=null){selected.EnsureVisible();tree.SelectedNode=selected;}
                    var mass=m.Specification().Sum(r=>r.TotalMassKg).ToString("0.###");
                    statusLabel.Text="Деталей: "+m.Instances.Count(i=>ArrayExclusions.IsActive(m,i.Id))+" • Масса: "+mass+" кг"
                        +(staleCount>0?" • Обновить видов: "+staleCount:"")
                        +(unmatchedCount>0?" • Неприм. правок: "+unmatchedCount:"");
                    statusLabel.ForeColor=staleCount>0||unmatchedCount>0?Color.DarkRed:SystemColors.ControlDarkDark;
                    tr.Commit();
                }
                UpdateSelectionControls();
            }
            catch(Exception ex)
            {
                statusLabel.Text="Не удалось обновить состав: "+ex.Message;
                statusLabel.ForeColor=Color.DarkRed;
            }
            finally{tree.EndUpdate();}
        }
    }
}
