using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.Runtime;
using AcApp=Autodesk.AutoCAD.ApplicationServices.Application;
[assembly: ExtensionApplication(typeof(KotNode.AutoCAD.CombGripRepair))]
namespace KotNode.AutoCAD
{
    // Repair only Knot-owned native combs touched by a completed grip command.
    // ObjectModified is observation-only: editing there would reenter AutoCAD.
    public sealed class CombGripRepair : IExtensionApplication
    {
        sealed class State
        {
            internal bool Tracking;
            internal readonly HashSet<ObjectId> Changed=new HashSet<ObjectId>();
            internal ObjectEventHandler Modified;
        }
        readonly Dictionary<Document,State> documents=new Dictionary<Document,State>();
        public void Initialize()
        {
            foreach(Document doc in AcApp.DocumentManager)Attach(doc);
            AcApp.DocumentManager.DocumentCreated+=Created;
            AcApp.DocumentManager.DocumentToBeDestroyed+=Destroyed;
        }
        public void Terminate()
        {
            AcApp.DocumentManager.DocumentCreated-=Created;
            AcApp.DocumentManager.DocumentToBeDestroyed-=Destroyed;
            foreach(var doc in new List<Document>(documents.Keys))Detach(doc);
        }
        void Created(object sender,DocumentCollectionEventArgs e)=>Attach(e.Document);
        void Destroyed(object sender,DocumentCollectionEventArgs e)=>Detach(e.Document);
        void Attach(Document doc)
        {
            if(documents.ContainsKey(doc))return;
            var state=new State();
            state.Modified=(sender,e)=>{if(state.Tracking&&e.DBObject is MLeader&&!e.DBObject.ObjectId.IsNull)state.Changed.Add(e.DBObject.ObjectId);};
            documents.Add(doc,state);
            doc.Database.ObjectModified+=state.Modified;
            doc.CommandWillStart+=Starting;doc.CommandEnded+=Ended;
            doc.CommandCancelled+=Cancelled;doc.CommandFailed+=Cancelled;
        }
        void Detach(Document doc)
        {
            if(!documents.TryGetValue(doc,out var state))return;
            doc.Database.ObjectModified-=state.Modified;
            doc.CommandWillStart-=Starting;doc.CommandEnded-=Ended;
            doc.CommandCancelled-=Cancelled;doc.CommandFailed-=Cancelled;
            documents.Remove(doc);
        }
        static bool Grip(string name)
        {
            name=(name??"").TrimStart('_','.').ToUpperInvariant();
            return name=="GRIP_STRETCH"||name=="GRIP_MOVE"||name=="STRETCH";
        }
        void Starting(object sender,CommandEventArgs e)
        {
            if(!(sender is Document doc)||!documents.TryGetValue(doc,out var state)||!Grip(e.GlobalCommandName))return;
            state.Changed.Clear();state.Tracking=true;
        }
        void Cancelled(object sender,CommandEventArgs e)
        {
            if(sender is Document doc&&documents.TryGetValue(doc,out var state)&&Grip(e.GlobalCommandName))
            {state.Tracking=false;state.Changed.Clear();}
        }
        void Ended(object sender,CommandEventArgs e)
        {
            if(!(sender is Document doc)||!documents.TryGetValue(doc,out var state)||!state.Tracking||!Grip(e.GlobalCommandName))return;
            state.Tracking=false;
            var ids=new List<ObjectId>(state.Changed);state.Changed.Clear();
            if(ids.Count==0)return;
            try
            {
                bool changed=false;
                using(doc.LockDocument())
                using(var tr=doc.Database.TransactionManager.StartTransaction())
                {
                    foreach(var id in ids)
                    {
                        if(id.IsErased||!(tr.GetObject(id,OpenMode.ForRead) is MLeader leader))continue;
                        var tag=ViewAnnotationDrawing.ReadTag(leader,tr);
                        if(tag?.Kind!="leader"||tag.LeaderLines==null||tag.LeaderLines.Length<2)continue;
                        changed|=ViewAnnotationDrawing.RepairCombRail(leader,tag.LeaderLines);
                    }
                    tr.Commit();
                }
                if(changed)doc.Editor.Regen();
            }
            catch(System.Exception ex)
            {
                Diagnostics.Begin("Восстановление полки гребёнки после ручки");
                doc.Editor.WriteMessage("\nKnot: не удалось выровнять полку гребёнки. Журнал: "+Diagnostics.Write(ex));
            }
        }
    }
}
