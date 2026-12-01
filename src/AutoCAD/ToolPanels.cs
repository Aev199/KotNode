using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Autodesk.AutoCAD.Windows;

namespace KotNode.AutoCAD
{
    // Independent native AutoCAD PaletteSets. Stable IDs preserve host docking settings.
    internal static class ToolPanels
    {
        sealed class Definition
        {
            internal string Name,Id;
            internal string[] Groups,Primary;
            internal Definition(string name,string id,string groups,string primary)
            {Name=name;Id=id;Groups=groups.Split('|');Primary=primary.Split(' ');}
            internal ToolAction[] Actions=>ToolCatalog.All.Where(t=>Groups.Contains(t.Group)).ToArray();
        }
        static readonly Definition[] Definitions={
            new Definition("Узлы","45810f50-b2b6-49b6-b621-ef3023f5d401","Узлы DWG","NANEW NAFAMILY NAACTIVEPICK NAFAMILYSAVE NANODERENAME NAMOVENODE"),
            new Definition("Детали","45810f50-b2b6-49b6-b621-ef3023f5d402","Детали","NAPIPE NAPLATE NAPOLYPLATE NACURVED NABEAM NAREBAR NAEDIT NACOPY NAARRAY NATRIM NAPLATECORNER NABEAMNOTCH"),
            new Definition("Параметры","45810f50-b2b6-49b6-b621-ef3023f5d403","Параметры","NAPARAMS NASOLVE"),
            new Definition("Виды","45810f50-b2b6-49b6-b621-ef3023f5d404","Виды","NAVIEW NASECTION NACROSS NAEDITVIEW NAUPDATEVIEW NAUPDATEVIEWS NALINEEDIT NAWELD NAWELDEDIT NAWELDSECTION"),
            new Definition("Оформление","45810f50-b2b6-49b6-b621-ef3023f5d405","Оформление","NADIM NAPOS NAWELDLEADER NAAXIS NASECTIONMARK NAANNOEDIT NAANNOLINKS NAANNODELETE"),
            new Definition("Листы и ведомости","45810f50-b2b6-49b6-b621-ef3023f5d406","Листы|Ведомости","NASHEET NASHEETSPEC NASHEETRENUMBER NASPEC NAVRS NAUPDATETABLES"),
            new Definition("Проект","45810f50-b2b6-49b6-b621-ef3023f5d407","Проект","NPROJECT2 NAPROJIMPORT NAPROJVRS NAPROJUPDATE")
        };
        static readonly Dictionary<string,PaletteSet> Panels=new Dictionary<string,PaletteSet>();
        static readonly List<Control> Surfaces=new List<Control>();
        static PaletteSet manager,catalog;
        static bool hasNode;
        static PaletteSet Create(string name,string id,Control view,Size size)
        {
            var p=new PaletteSet("Knot — "+name,new Guid(id)){
                Size=size,MinimumSize=new Size(220,100),KeepFocus=false,
                Style=PaletteSetStyles.ShowCloseButton|PaletteSetStyles.ShowAutoHideButton
            };
            p.Add(name,view);Surfaces.Add(view);ApplyAvailability(view);return p;
        }
        static FlowLayoutPanel Flow()=>new FlowLayoutPanel{
            Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new Padding(5)
        };
        static PaletteButton Button(string text,Action action)
        {
            var b=new PaletteButton{Text=text,AutoSize=false,Width=198,Height=30,Margin=new Padding(2),AutoEllipsis=true};
            b.Click+=(s,e)=>action();return b;
        }
        static PaletteButton ToolButton(ToolAction tool,ToolTip tip)
        {
            var b=Button(tool.Title,()=>ConstructorPanel.Queue(tool.Command));
            b.Tag=tool;b.AccessibleName=tool.Title+" ("+tool.Command+")";tip.SetToolTip(b,b.AccessibleName);return b;
        }
        static void Show(Definition def)
        {
            if(!Panels.TryGetValue(def.Id,out var p))
            {
                var view=Flow();
                var tip=new ToolTip{ShowAlways=true};
                var menu=new ContextMenuStrip();
                view.Disposed+=(s,e)=>{tip.Dispose();menu.Dispose();};
                var actions=def.Actions;
                foreach(var cmd in def.Primary)
                    view.Controls.Add(ToolButton(actions.Single(t=>t.Command==cmd),tip));
                foreach(var tool in actions.Where(t=>!def.Primary.Contains(t.Command)))
                {
                    var item=menu.Items.Add(tool.Title+" ("+tool.Command+")",null,(s,e)=>ConstructorPanel.Queue(tool.Command));
                    item.Tag=tool;
                }
                if(menu.Items.Count>0)
                {
                    PaletteButton more=null;
                    more=Button("Ещё ▾",()=>{
                        foreach(ToolStripItem item in menu.Items)
                            if(item.Tag is ToolAction t)item.Enabled=!t.RequiresNode||hasNode;
                        menu.Show(more,new Point(0,more.Height));
                    });
                    view.Controls.Add(more);
                }
                KnotTheme.Surface(view);
                p=Create(def.Name,def.Id,view,new Size(250,Math.Min(470,100+view.Controls.Count*34)));
                Panels.Add(def.Id,p);
            }
            p.Visible=true;
        }
        internal static void ShowManager()
        {
            if(manager==null)
            {
                var view=Flow();
                foreach(var d in Definitions)
                    view.Controls.Add(Button(d.Name,()=>Show(d)));
                view.Controls.Add(Button("Открыть все",()=>{foreach(var d in Definitions)Show(d);}));
                view.Controls.Add(Button("Скрыть все",()=>{foreach(var p in Panels.Values)p.Visible=false;}));
                view.Controls.Add(Button("Каталог команд",ShowCatalog));
                KnotTheme.Surface(view);
                manager=Create("Панели","45810f50-b2b6-49b6-b621-ef3023f5d408",view,new Size(250,420));
            }
            manager.Visible=true;
        }
        internal static void ShowCatalog()
        {
            if(catalog==null)
            {
                var root=new Panel{Dock=DockStyle.Fill,Padding=new Padding(5)};
                var search=new TextBox{Dock=DockStyle.Top,AccessibleName="Поиск инструментов"};
                var view=Flow();
                var tip=new ToolTip{ShowAlways=true};
                root.Disposed+=(s,e)=>tip.Dispose();
                Action populate=()=>{
                    view.SuspendLayout();
                    try{
                        foreach(Control child in view.Controls.Cast<Control>().ToArray())child.Dispose();
                        string query=search.Text.Trim();
                        foreach(var group in ToolCatalog.All.Where(t=>(t.Title+" "+t.Group+" "+t.Command).IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0).GroupBy(t=>t.Group))
                        {
                            view.Controls.Add(new Label{Text=group.Key,AutoSize=true,Margin=new Padding(3,8,3,2)});
                            foreach(var tool in group)
                            {
                                var b=ToolButton(tool,tip);b.Text=tool.Title+" ("+tool.Command+")";b.Width=330;
                                view.Controls.Add(b);
                            }
                        }
                        ApplyAvailability(view);
                    }finally{view.ResumeLayout(true);}
                };
                search.TextChanged+=(s,e)=>populate();
                root.Controls.Add(view);root.Controls.Add(search);populate();
                KnotTheme.Surface(root);
                catalog=Create("Инструменты","45810f50-b2b6-49b6-b621-ef3023f5d409",root,new Size(390,520));
            }
            catalog.Visible=true;
        }
        internal static void SetNodeAvailability(bool value)
        {
            hasNode=value;
            foreach(var surface in Surfaces)ApplyAvailability(surface);
        }
        static void ApplyAvailability(Control control)
        {
            if(control.Tag is ToolAction t)control.Enabled=!t.RequiresNode||hasNode;
            foreach(Control child in control.Controls)ApplyAvailability(child);
        }
    }
}
