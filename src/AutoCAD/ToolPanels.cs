using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;

namespace KotNode.AutoCAD
{
    // Native classic toolbars, not PaletteSets. AcCui is supplied by the installed AutoCAD.
    // Resolve it at runtime so managed CI does not require a licensed AutoCAD installation.
    internal static class ToolPanels
    {
        const string GroupName="KNOTTOOLS";
        sealed class Definition
        {
            internal string Name,Id;
            internal string[] Groups,Primary;
            internal Definition(string name,string id,string groups,string primary)
            {Name=name;Id=id;Groups=groups.Split('|');Primary=primary.Split(' ');}
            internal ToolAction[] Actions=>ToolCatalog.All.Where(t=>Groups.Contains(t.Group)).ToArray();
        }
        static readonly Definition[] Definitions={
            new Definition("Узлы","45810f50-b2b6-49b6-b621-ef3023f5d401","Узлы DWG","NACONSTRUCTOR NANEW NAFAMILY NAACTIVEPICK NAFAMILYSAVE NANODERENAME NANODESETTINGS NAMOVENODE NANODESELECT"),
            new Definition("Детали","45810f50-b2b6-49b6-b621-ef3023f5d402","Детали","NAPIPE NAPLATE NAPOLYPLATE NACURVED NABEAM NAREBAR NAEDIT NACOPY NAARRAY NADETACH NADELETE NATRIM NAPLATEFIT NAPLATECORNER NABEAMNOTCH"),
            new Definition("Параметры","45810f50-b2b6-49b6-b621-ef3023f5d403","Параметры","NAPARAMS NAARRAYEXCLUDE NAARRAYITEMS NASOLVE"),
            new Definition("Виды","45810f50-b2b6-49b6-b621-ef3023f5d404","Виды","NAVIEW NASECTION NACROSS NAEDITVIEW NAUPDATEVIEW NAUPDATEVIEWS NALINEEDIT NALINEFIX NAWELD NAWELDEDIT NAWELDSECTION NAWELDDELETE NAWELDGROUP NAWELDGROUPDELETE NALINERESET NAWELDRESET"),
            new Definition("Оформление","45810f50-b2b6-49b6-b621-ef3023f5d405","Оформление","NACOLORS NADIM NADIMCHAIN NAANGDIM NABREAK NAPOS NACOMBLEADER NAWELDLEADER NAAXIS NASECTIONMARK NAANNOEDIT NAANNOLINKS NAANNODELETE NAANNORESET"),
            new Definition("Листы и ведомости","45810f50-b2b6-49b6-b621-ef3023f5d406","Листы|Ведомости","NASHEET NASHEETSPEC NASHEETVRS NASHEETDETAILS NASHEETRENUMBER NADETAILS NAUPDATETABLES NAEXPORTCSV"),
            new Definition("Проект","45810f50-b2b6-49b6-b621-ef3023f5d407","Проект","NPROJECT2 NAPROJIMPORT NAPROJVRS NAPROJUPDATE")
        };
        static string Root=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Knot","AutoCAD2021","Cui");
        static string CuiPath=>Path.Combine(Root,"Knot-tools-v8.cuix");
        static Assembly CuiAssembly()
        {
            var loaded=AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a=>a.GetName().Name.Equals("AcCui",StringComparison.OrdinalIgnoreCase));
            if(loaded!=null)return loaded;
            var path=Path.Combine(Path.GetDirectoryName(typeof(AcApp).Assembly.Location),"AcCui.dll");
            return Assembly.LoadFrom(path);
        }
        static object New(Assembly a,string name,params object[] args)
            =>Activator.CreateInstance(a.GetType("Autodesk.AutoCAD.Customization."+name,true),args);
        static void Generate()
        {
            Directory.CreateDirectory(Root);
            string temp=Path.Combine(Root,"build-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                var a=CuiAssembly();
                dynamic section=New(a,"CustomizationSection");
                section.MenuGroupName=GroupName;
                object group=section.MenuGroup;
                object macros=New(a,"MacroGroup","KnotCommands",group);
                foreach(var def in Definitions)
                {
                    dynamic bar=New(a,"Toolbar","Knot — "+def.Name,group);
                    foreach(var cmd in def.Primary)
                    {
                        var t=def.Actions.Single(x=>x.Command==cmd);
                        string id="ID_KNOT_"+cmd;
                        string small=Path.Combine(temp,cmd+"_16.png");
                        string large=Path.Combine(temp,cmd+"_32.png");
                        ToolbarIcons.Save(cmd,16,small);ToolbarIcons.Save(cmd,32,large);
                        dynamic macro=New(a,"MenuMacro",macros,t.Title,"^C^C"+cmd+" ",id);
                        macro.macro.SmallImage=small;
                        macro.macro.LargeImage=large;
                        macro.macro.HelpString=t.Title+" ("+cmd+")";
                        macro.macro.CLICommand=cmd;
                        int before=bar.ToolbarItems.Count;
                        dynamic button=New(a,"ToolbarButton",id,t.Title,(object)bar,-1);
                        // Some releases attach the new button in its constructor.
                        if(bar.ToolbarItems.Count==before)bar.ToolbarItems.Add(button);
                    }
                }
                string generated=Path.Combine(temp,"Knot.cuix");
                section.SaveAs(generated);
                if(!File.Exists(generated)||new FileInfo(generated).Length<256)
                    throw new InvalidOperationException("AutoCAD не сформировал частичный CUIx.");
                File.Copy(generated,CuiPath,false);
            }
            finally
            {
                try{Directory.Delete(temp,true);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
        static dynamic LoadedGroup()
        {
            dynamic app=AcApp.AcadApplication;
            dynamic groups=app.MenuGroups;
            for(int i=0;i<(int)groups.Count;i++)
            {
                dynamic group=groups.Item(i);
                if(string.Equals((string)group.Name,GroupName,StringComparison.OrdinalIgnoreCase))return group;
            }
            return null;
        }
        internal static void ShowManager()
        {
            try
            {
                dynamic group=LoadedGroup();
                if(!File.Exists(CuiPath))Generate();
                if(group!=null&&!string.Equals(Path.GetFullPath((string)group.MenuFileName),CuiPath,StringComparison.OrdinalIgnoreCase))
                {
                    group.Unload();group=null;
                }
                if(group==null)
                {
                    dynamic app=AcApp.AcadApplication;
                    group=app.MenuGroups.Load(CuiPath,false);
                    // Dock only on the initial load. Never reset existing user layout.
                    dynamic bars=group.Toolbars;
                    for(int i=0;i<(int)bars.Count;i++){dynamic bar=bars.Item(i);bar.Visible=true;bar.Dock(0);}
                }
                else
                {
                    dynamic bars=group.Toolbars;
                    for(int i=0;i<(int)bars.Count;i++)bars.Item(i).Visible=true;
                }
                AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\nKnot: классические панели инструментов открыты.");
            }
            catch(Exception ex){Report(ex);}
        }
        internal static void Hide()
        {
            try
            {
                dynamic group=LoadedGroup();if(group==null)return;
                dynamic bars=group.Toolbars;
                for(int i=0;i<(int)bars.Count;i++)bars.Item(i).Visible=false;
            }
            catch(Exception ex){Report(ex);}
        }
        static void Report(Exception ex)
        {
            var log=Diagnostics.Write(ex);
            AcApp.DocumentManager.MdiActiveDocument?.Editor.WriteMessage("\nKnot CUIx: "+ex.GetBaseException().Message+"\nЖурнал: "+log);
        }
        // Rare commands remain available without adding another dockable palette.
        internal static void ShowCatalog()
        {
            string command=null;
            using(var form=new Form{Text="Knot — инструменты",StartPosition=FormStartPosition.CenterParent,Size=new Size(540,580),MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false})
            using(var search=new TextBox{Dock=DockStyle.Top,AccessibleName="Поиск инструментов"})
            using(var list=new ListBox{Dock=DockStyle.Fill,IntegralHeight=false})
            using(var run=new Button{Text="Выполнить",Dock=DockStyle.Bottom,Height=34,Enabled=false})
            {
                Action populate=()=>{
                    list.BeginUpdate();
                    try{
                        list.Items.Clear();string query=search.Text.Trim();
                        foreach(var t in ToolCatalog.All.Where(t=>(t.Title+" "+t.Group+" "+t.Command).IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0))
                            list.Items.Add(new Choice{Tool=t});
                        if(list.Items.Count>0)list.SelectedIndex=0;
                        run.Enabled=list.SelectedItem!=null;
                    }finally{list.EndUpdate();}
                };
                Action choose=()=>{
                    if(list.SelectedItem is Choice c){command=c.Tool.Command;form.DialogResult=DialogResult.OK;form.Close();}
                };
                list.SelectedIndexChanged+=(s,e)=>run.Enabled=list.SelectedItem!=null;
                list.DoubleClick+=(s,e)=>choose();
                run.Click+=(s,e)=>choose();
                search.TextChanged+=(s,e)=>populate();
                form.Controls.Add(list);form.Controls.Add(run);form.Controls.Add(search);form.AcceptButton=run;
                KnotTheme.Surface(form);populate();
                if(AcApp.ShowModalDialog(form)!=DialogResult.OK)return;
            }
            if(command!=null)ConstructorPanel.Queue(command);
        }
        sealed class Choice
        {
            internal ToolAction Tool;
            public override string ToString()=>Tool.Group+"  |  "+Tool.Title+" ("+Tool.Command+")";
        }
    }
}
