using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    // A drawing scene contains solved geometry only; construction dependencies
    // remain in the original assembly and must never be solved on this subset.
    public static class ViewComposition
    {
        public static AssemblyMark Scene(AssemblyMark source,IList<Guid> includedPartIds,bool singlePartDetail=false)
        {
            source.Validate();
            Guard.Require(!singlePartDetail||includedPartIds!=null&&includedPartIds.Count==1,"Для эскиза выберите одну позицию.");
            if(!singlePartDetail&&includedPartIds==null&&ArrayExclusions.ExcludedIds(source).Count==0)return source;
            includedPartIds=includedPartIds??source.Parts.Select(p=>p.Id).ToList();
            Guard.Require(includedPartIds.Count>0,"Выберите хотя бы одну деталь представления.");
            var ids=new HashSet<Guid>(includedPartIds);
            Guard.Require(singlePartDetail||ids.All(id=>source.Parts.Any(p=>p.Id==id)),"Деталь состава представления удалена. Измените состав в NAEDITVIEW.");
            var scene=new AssemblyMark {
                Schema=source.Schema,Id=source.Id,Code=source.Code,Name=source.Name,
                Parts=source.Parts.Where(p=>ids.Contains(p.Id)).Select(p=>Json.Copy(p)).ToList(),
                Instances=source.Instances.Where(i=>ids.Contains(i.PartId)&&ArrayExclusions.IsActive(source,i.Id)).Select(p=>Json.Copy(p)).ToList()
            };
            Guard.Require(singlePartDetail||scene.Instances.Count>0,"В выбранном составе нет экземпляров деталей.");
            if(singlePartDetail)scene.Instances=scene.Instances.Take(1).ToList();
            scene.Validate();return scene;
        }
        public static RigidPlacement LocalPlane(double offset,bool reverse=false)
        {
            Guard.Require(Guard.Finite(offset),"Некорректное смещение плоскости.");
            return new RigidPlacement {Origin=new Vector3(0,0,offset),AxisY=new Vector3(0,reverse?-1:1,0)};
        }
    }
}
