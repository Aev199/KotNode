using System;
using System.Collections.Generic;
using System.Linq;

namespace KotNode.Core
{
    // Derived at rebuild time, never persisted over the user's references.
    // Active means that dependencies exist; geometry still needs resolving.
    public enum AnnotationReferenceState { Active=0, Dormant=1, Lost=2 }

    public sealed class AnnotationLifecycle
    {
        readonly AssemblyMark mark;
        readonly HashSet<Guid> instances;
        readonly HashSet<Guid> excluded;
        readonly HashSet<Guid> omitted;
        readonly HashSet<Guid> dormant;
        readonly Dictionary<Guid,PlacementRule> arrays;
        readonly List<ViewWeldOverlay> welds;
        readonly Dictionary<Guid,Dictionary<string,AnnotationReferenceState>> connectionStates=new Dictionary<Guid,Dictionary<string,AnnotationReferenceState>>();

        public AnnotationLifecycle(AssemblyMark mark,IEnumerable<ViewWeldOverlay> welds=null,IEnumerable<Guid> omittedInstances=null)
        {
            this.mark=mark;omitted=new HashSet<Guid>(omittedInstances??Enumerable.Empty<Guid>());
            instances=new HashSet<Guid>(mark?.Instances.Select(i=>i.Id)??Enumerable.Empty<Guid>());
            excluded=ArrayExclusions.ExcludedIds(mark);
            var rules=(mark?.PlacementRules??new List<PlacementRule>()).Where(r=>PlacementArrays.IsArray(r.Kind)).ToList();
            arrays=rules.ToDictionary(r=>r.Id);
            dormant=new HashSet<Guid>(rules.SelectMany(r=>r.DormantCells??new List<ArraySlotIdentity>()).Select(c=>c.InstanceId));
            this.welds=(welds??Enumerable.Empty<ViewWeldOverlay>()).ToList();
        }

        public static AnnotationReferenceState Combine(IEnumerable<AnnotationReferenceState> states)
            =>states.DefaultIfEmpty(AnnotationReferenceState.Active).Max();

        public AnnotationReferenceState Instance(Guid id)
        {
            // Without model context preserve the legacy geometry-only API.
            if(mark==null||id==Guid.Empty)return AnnotationReferenceState.Active;
            if(instances.Contains(id))return excluded.Contains(id)||omitted.Contains(id)?AnnotationReferenceState.Dormant:AnnotationReferenceState.Active;
            return dormant.Contains(id)?AnnotationReferenceState.Dormant:AnnotationReferenceState.Lost;
        }

        public AnnotationReferenceState Array(Guid id)
        {
            if(mark==null)return AnnotationReferenceState.Active;
            if(!arrays.TryGetValue(id,out var rule))return AnnotationReferenceState.Lost;
            var states=ArrayAnchors.Cells(rule).Select(Instance).ToList();
            return states.Contains(AnnotationReferenceState.Active)?AnnotationReferenceState.Active:Combine(states);
        }

        AnnotationReferenceState ConnectionState(Guid id,string slot)
        {
            if(!WeldConnections.ValidKey(slot))return AnnotationReferenceState.Lost;
            if(!connectionStates.TryGetValue(id,out var states))
            {
                var rule=mark?.WeldConnectionRules?.FirstOrDefault(r=>r.Id==id);
                if(rule==null)return AnnotationReferenceState.Lost;
                states=WeldConnections.Resolve(mark,rule).ToDictionary(c=>c.SlotKey,c=>c.State==AnnotationReferenceState.Active&&(omitted.Contains(c.PrimaryId)||omitted.Contains(c.SecondaryId))?AnnotationReferenceState.Dormant:c.State);connectionStates.Add(id,states);
            }
            return states.TryGetValue(slot,out var state)?state:states.Values.Any(s=>s==AnnotationReferenceState.Lost)?AnnotationReferenceState.Lost:AnnotationReferenceState.Dormant;
        }
        public AnnotationReferenceState Anchor(ViewAnchor anchor)
        {
            if(anchor==null)return AnnotationReferenceState.Lost;
            if(anchor.WeldConnectionRuleId!=Guid.Empty)
            {
                var connectionState=ConnectionState(anchor.WeldConnectionRuleId,anchor.WeldConnectionSlot);
                if(anchor.Kind==ViewAnchorKind.WeldMidpoint)
                {
                    if(connectionState!=AnnotationReferenceState.Active)return connectionState;
                    var logical=mark==null?Guid.Empty:WeldConnections.ConnectionId(mark,anchor.WeldConnectionRuleId,anchor.WeldConnectionSlot);
                    var images=welds.Where(w=>w.ConnectionId==logical).Select(Weld).ToList();
                    return images.Count==0||images.Contains(AnnotationReferenceState.Active)?connectionState:Combine(images);
                }
                var point=WeldConnections.CurrentAnchor(mark,anchor);point.WeldConnectionRuleId=Guid.Empty;
                return Combine(new[]{connectionState,Anchor(point)});
            }
            if(anchor.Kind==ViewAnchorKind.WeldMidpoint)
            {
                var found=welds.Where(w=>w.Id==anchor.WeldId||w.GroupId==anchor.WeldId).ToList();
                if(found.Count==0)return AnnotationReferenceState.Lost;
                var states=found.Select(Weld).ToList();
                // A grouped leader can use the remaining live presentations.
                if(states.Contains(AnnotationReferenceState.Active))return AnnotationReferenceState.Active;
                return Combine(states);
            }
            var effective=anchor;
            AnnotationReferenceState state;
            if(anchor.ArrayRuleId!=Guid.Empty&&mark!=null)
            {
                if(!arrays.TryGetValue(anchor.ArrayRuleId,out var rule))return AnnotationReferenceState.Lost;
                effective=ArrayAnchors.Current(mark,anchor);
                // An existing rule owns the role even while its slot is absent.
                var slot=ArrayAnchors.Slot(rule,anchor);
                state=slot==Guid.Empty?AnnotationReferenceState.Dormant:Instance(slot);
                if(effective==null&&anchor.Secondary!=null&&anchor.Secondary.ArrayRuleId==Guid.Empty&&
                    anchor.Secondary.InstanceId==anchor.InstanceId)return state;
            }
            else state=Instance(anchor.InstanceId);
            if(anchor.Secondary!=null)
                state=Combine(new[]{state,Anchor((effective??anchor).Secondary)});
            return state;
        }

        public AnnotationReferenceState Weld(ViewWeldOverlay weld)
        {
            var states=new List<AnnotationReferenceState>{Instance(weld.InstanceId)};
            if(weld.ConnectionRuleId!=Guid.Empty)states.Add(ConnectionState(weld.ConnectionRuleId,weld.ConnectionSlotKey));
            if(weld.SectionOnly)
            {
                if(weld.SectionAnchor!=null)states.Add(Anchor(weld.SectionAnchor));
                if(weld.SecondSectionAnchor!=null)states.Add(Anchor(weld.SecondSectionAnchor));
                if(weld.EndSectionAnchor!=null)states.Add(Anchor(weld.EndSectionAnchor));
            }
            if(weld.StartBoundary!=null)states.Add(Anchor(weld.StartBoundary.Edge));
            if(weld.EndBoundary!=null)states.Add(Anchor(weld.EndBoundary.Edge));
            return Combine(states);
        }

        public AnnotationReferenceState Dimension(ViewDimension dimension)
        {
            var chain=dimension.Chain;
            if(chain!=null)
            {
                // The template's original instance may be dormant: the chain
                // resolves that template independently on each current cell.
                var states=new List<AnnotationReferenceState>{Array(chain.ArrayRuleId)};
                if(chain.Start!=null)states.Add(Anchor(chain.Start));
                if(chain.End!=null)states.Add(Anchor(chain.End));
                return Combine(states);
            }
            var anchors=new List<ViewAnchor>{dimension.AnchorA};
            if(dimension.Kind!=ViewDimensionKind.Radius&&dimension.Kind!=ViewDimensionKind.Diameter)anchors.Add(dimension.AnchorB);
            if(dimension.Kind==ViewDimensionKind.Angular&&!dimension.AngularByLines)anchors.Add(dimension.Vertex);
            return Combine(anchors.Select(Anchor));
        }
    }
}
