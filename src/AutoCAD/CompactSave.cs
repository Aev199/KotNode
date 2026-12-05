using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using KotNode.Core;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
namespace KotNode.AutoCAD
{
    internal sealed class CompactSave
    {
        readonly CompactSavePreference preference=new CompactSavePreference();
        readonly Dictionary<Document,int> saves=new Dictionary<Document,int>();
        static int Read()=>Convert.ToInt32(AcApp.GetSystemVariable("ISAVEPERCENT"));
        static void Write(int value)=>AcApp.SetSystemVariable("ISAVEPERCENT",value);
        internal void Attach(Document doc)
        {
            if(saves.ContainsKey(doc))return;
            saves.Add(doc,0);doc.CommandWillStart+=Starting;doc.CommandEnded+=Finished;
            doc.CommandCancelled+=Finished;doc.CommandFailed+=Finished;
        }
        internal void Detach(Document doc)
        {
            if(!saves.TryGetValue(doc,out var depth))return;
            doc.CommandWillStart-=Starting;doc.CommandEnded-=Finished;
            doc.CommandCancelled-=Finished;doc.CommandFailed-=Finished;
            saves.Remove(doc);
            for(int i=0;i<depth;i++)Restore();
        }
        void Starting(object sender,CommandEventArgs e)
        {
            if(!(sender is Document doc)||!saves.ContainsKey(doc)||!CompactSavePreference.IsSave(e.GlobalCommandName))return;
            try
            {
                using(var tr=doc.Database.TransactionManager.StartOpenCloseTransaction())
                {
                    var root=(DBDictionary)tr.GetObject(doc.Database.NamedObjectsDictionaryId,OpenMode.ForRead);
                    if(!root.Contains("KOTNODE_DRAWING_NODES_1")&&!root.Contains("KOTNODE_ASSEMBLY_1"))return;
                }
                preference.Begin(Read,Write);saves[doc]++;
            }
            catch(System.Exception ex){Diagnostics.Write(ex);}
        }
        void Finished(object sender,CommandEventArgs e)
        {
            if(!(sender is Document doc)||!CompactSavePreference.IsSave(e.GlobalCommandName)||!saves.TryGetValue(doc,out var depth)||depth==0)return;
            saves[doc]=depth-1;Restore();
        }
        void Restore()
        {
            try{preference.End(Read,Write);}catch(System.Exception ex){Diagnostics.Write(ex);}
        }
    }
}
