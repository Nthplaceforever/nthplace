using System;
using System.Collections.Generic;
using UnityEngine;

namespace Nthplace
{
    // Where agents stand in the arc when there are teams in it. Each lead's slot
    // is as wide as its own cluster (TeamLinks.ClusterHalfAngle), so that
    // nothing else stands inside it, and agents working on a lead's project
    // stand next to that lead. When it would all pass 330 degrees, everything in
    // the arc is squeezed by the same amount: places, terminals and clusters. So
    // clusters never overlap. With no team, the arc is evenly spaced as before.
    public static class ArcPlan
    {
        const float Gap = 3f;         // degrees between a cluster and its neighbours
        const float Widest = 330f;    // past this the arc would meet itself behind the user

        // How much of its natural size everything in the arc was last given; 1
        // unless it was too crowded.
        public static float Squeeze { get; private set; } = 1f;

        // Moves the agents sharing a lead's project to either side of that lead.
        public static void Arrange(List<AgentView> ordered)
        {
            var beside = new List<AgentView>();
            foreach (AgentView view in ordered)
                if (view != null && view.AgentName != GuideOrb.GuideName && !TeamLinks.IsWorker(view.AgentName)
                    && !TeamLinks.IsLead(view.AgentName) && ProjectGroups.LeadBeside(view.AgentName) != null)
                    beside.Add(view);
            if (beside.Count == 0) return;
            // By name, so that laying out twice gives the same places.
            beside.Sort((a, b) => string.CompareOrdinal(a.AgentName, b.AgentName));
            foreach (AgentView view in beside) ordered.Remove(view);
            foreach (AgentView boss in ordered.FindAll(view => view != null && TeamLinks.IsLead(view.AgentName)))
            {
                List<AgentView> its = beside.FindAll(view => ProjectGroups.LeadBeside(view.AgentName) == boss.AgentName);
                int lead = ordered.IndexOf(boss);
                int left = lead, rights = 0;
                for (int i = 0; i < its.Count; i++)
                {
                    if (i % 2 == 0) { ordered.Insert(lead + 1 + rights, its[i]); rights++; }
                    else { ordered.Insert(left, its[i]); lead++; }
                    beside.Remove(its[i]);
                }
            }
            ordered.AddRange(beside); // their lead is not in the scene
        }

        // The angle of each agent in the arc, in degrees, centred on straight
        // ahead, and Squeeze to go with it. The agents must be at their natural
        // size when this is asked. step: the usual angle between neighbours.
        public static List<float> Angles(List<AgentView> arc, float step, float distance)
        {
            var angles = new List<float>(arc.Count);
            float at = 0f;
            for (int i = 0; i < arc.Count; i++)
            {
                if (i > 0)
                {
                    AgentView a = arc[i - 1], b = arc[i];
                    float apart = step;
                    if (TeamLinks.IsLead(a.AgentName) || TeamLinks.IsLead(b.AgentName))
                        apart = Mathf.Max(step, Half(a, distance) + Half(b, distance) + Gap);
                    at += apart;
                }
                angles.Add(at);
            }
            // From the outer edge of one end to the outer edge of the other.
            float all = arc.Count > 0 ? at + Half(arc[0], distance) + Half(arc[arc.Count - 1], distance) : 0f;
            Squeeze = all > Widest ? Widest / all : 1f;
            for (int i = 0; i < angles.Count; i++) angles[i] = (angles[i] - at / 2f) * Squeeze;
            return angles;
        }

        // Half the angle one agent takes up: a lead with its cluster, anyone
        // else its terminal.
        static float Half(AgentView view, float distance)
        {
            if (TeamLinks.IsLead(view.AgentName)) return TeamLinks.ClusterHalfAngle(view, distance);
            return Mathf.Atan2((view.Size.x / 2f + 0.006f) * view.transform.localScale.x, distance) * Mathf.Rad2Deg;
        }
    }
}
