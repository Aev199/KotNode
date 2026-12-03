using System.Collections.Generic;
using System.Linq;
using KotNode.Core;
namespace KotNode.AutoCAD
{
    internal static class RuleViewAnnotations
    {
        internal static IEnumerable<ViewDimension> CachedDimensions(AssemblyViews.ViewData data)
            =>(data.Dimensions??new List<ViewDimension>()).Concat(AnnotationRules.Members(data.AnnotationRules).Where(m=>m.Content?.Dimension!=null).Select(m=>m.Content.Dimension));
        internal static IEnumerable<ViewLeader> CachedLeaders(AssemblyViews.ViewData data)
            =>(data.Leaders??new List<ViewLeader>()).Concat(AnnotationRules.Members(data.AnnotationRules).Where(m=>m.Content?.Leader!=null).Select(m=>m.Content.Leader));
        internal static IEnumerable<ViewSectionCallout> CachedCallouts(AssemblyViews.ViewData data)
            =>(data.SectionCallouts??new List<ViewSectionCallout>()).Concat(AnnotationRules.Members(data.AnnotationRules).Where(m=>m.Content?.Callout!=null).Select(m=>m.Content.Callout));
    }
}
