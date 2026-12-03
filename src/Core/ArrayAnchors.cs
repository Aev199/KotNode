using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    public enum ArrayAnchorRole { Cell=0, First=1, Last=2, Middle=3 }
    public static class ArrayAnchors
    {
        public static PlacementRule Owner(AssemblyMark mark,Guid instanceId)
            =>mark.PlacementRules.FirstOrDefault(r=>PlacementArrays.IsArray(r.Kind)&&
                (r.TargetInstanceId==instanceId||(r.GeneratedInstanceIds??new List<Guid>()).Contains(instanceId)));
        public static List<Guid> Cells(PlacementRule rule)
            =>new[]{rule.TargetInstanceId}.Concat(rule.GeneratedInstanceIds??new List<Guid>()).ToList();
        public static int Columns(PlacementRule rule)=>rule.Kind==PlacementRuleKind.RectangularArray?Math.Max(1,rule.GridColumns):Cells(rule).Count;
        static int Index(ArrayAnchorRole role,int cell,int count)
        {
            switch(role){case ArrayAnchorRole.First:return 0;case ArrayAnchorRole.Last:return count-1;case ArrayAnchorRole.Middle:return (count-1)/2;default:return cell;}
        }
        public static Guid Slot(PlacementRule rule,ViewAnchor anchor)
        {
            var cells=Cells(rule);int columns=Columns(rule),rows=(cells.Count+columns-1)/columns;
            int x=Index(anchor.ColumnRole,anchor.Column,columns),y=Index(anchor.RowRole,anchor.Row,rows);
            if(x<0||x>=columns||y<0||y>=rows||y*columns+x>=cells.Count)return Guid.Empty;
            return cells[y*columns+x];
        }
        public static ViewAnchor Current(AssemblyMark mark,ViewAnchor anchor)
        {
            if(anchor==null)return null;
            if(anchor.ArrayRuleId==Guid.Empty)return mark!=null&&!ArrayExclusions.IsActive(mark,anchor.InstanceId)?null:anchor;
            if(mark==null)return null;
            var rule=mark.PlacementRules.SingleOrDefault(r=>r.Id==anchor.ArrayRuleId&&PlacementArrays.IsArray(r.Kind));
            if(rule==null)return null;
            var id=Slot(rule,anchor);if(id==Guid.Empty)return null;
            if(!mark.Instances.Any(i=>i.Id==id)||!ArrayExclusions.IsActive(mark,id))return null;
            var copy=Json.Copy(anchor);copy.InstanceId=id;copy.ArrayRuleId=Guid.Empty;
            if(copy.Secondary!=null&&copy.Secondary.InstanceId==anchor.InstanceId&&copy.Secondary.ArrayRuleId==Guid.Empty)copy.Secondary.InstanceId=id;
            return copy;
        }
        public static ViewAnchor Bind(ViewAnchor anchor,PlacementRule rule,ArrayAnchorRole column,ArrayAnchorRole row,int x,int y)
        {
            ViewAnnotations.ValidateAnchor(anchor);
            Guard.Require(rule!=null&&PlacementArrays.IsArray(rule.Kind)&&Enum.IsDefined(typeof(ArrayAnchorRole),column)&&
                Enum.IsDefined(typeof(ArrayAnchorRole),row)&&x>=0&&y>=0,"Неверная привязка к массиву.");
            var copy=Json.Copy(anchor);copy.ArrayRuleId=rule.Id;copy.ColumnRole=column;copy.RowRole=row;copy.Column=x;copy.Row=y;return copy;
        }
    }
}
