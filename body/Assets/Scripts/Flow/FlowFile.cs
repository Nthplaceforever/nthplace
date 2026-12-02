using System;
using System.Collections.Generic;
using UnityEngine;

namespace Nthplace
{
    // A Delta-flow map is data: one JSON file that says what the points are,
    // who is responsible for each, how data moves between them, and the story
    // in steps. docs/delta-flow.md is the format; brain/src/flows.ts checks the
    // same rules on the PC, and the two must agree.
    //
    // Places are given in a box, not in metres: x from -1 (left) to 1 (right),
    // y from 0 (bottom) to 1 (top), z from 0 (the back) to 1 (nearest the
    // person looking). Whoever draws the map decides how large the box is.
    [Serializable]
    public class FlowSource
    {
        public string id = "", title = "", url = "";
    }

    [Serializable]
    public class FlowNode
    {
        public string id = "", label = "", kind = "step", owner = "", note = "", cite = "";
        public string side = "";        // where the label goes: "above", "below", or empty to let the map choose
        public string inside = "";      // another map's id: the map that shows this point in detail
        public string[] files = new string[0];      // the project's files or folders this point stands for
        public float[] at;

        public Vector3 At => at != null && at.Length >= 3
            ? new Vector3(Mathf.Clamp(at[0], -1f, 1f), Mathf.Clamp01(at[1]), Mathf.Clamp01(at[2]))
            : new Vector3(0f, 0.5f, 0f);
    }

    [Serializable]
    public class FlowLink
    {
        public string from = "", to = "", label = "", kind = "data";
        public bool Fault => kind == "fault";
    }

    [Serializable]
    public class FlowStep
    {
        public string title = "", text = "", time = "", cite = "";
        public string[] nodes = new string[0];
        public string[] links = new string[0];      // each "from>to"
    }

    [Serializable]
    public class FlowFile
    {
        public const int Format = 1;
        public const int MostNodes = 40, MostLinks = 80, MostSteps = 30, MostSources = 12;
        public static readonly string[] Kinds = { "source", "step", "check", "store", "fault", "outcome" };

        public int format;
        public string id = "", name = "", summary = "";
        public FlowSource[] sources = new FlowSource[0];
        public FlowNode[] nodes = new FlowNode[0];
        public FlowLink[] links = new FlowLink[0];
        public FlowStep[] steps = new FlowStep[0];

        public static string Key(string from, string to) => from + ">" + to;

        public int NodeIndex(string nodeId)
        {
            for (int i = 0; i < nodes.Length; i++) if (nodes[i].id == nodeId) return i;
            return -1;
        }

        public int LinkIndex(string key)
        {
            for (int i = 0; i < links.Length; i++) if (Key(links[i].from, links[i].to) == key) return i;
            return -1;
        }

        public FlowSource Source(string sourceId)
        {
            if (string.IsNullOrEmpty(sourceId)) return null;
            foreach (FlowSource source in sources) if (source.id == sourceId) return source;
            return null;
        }

        // The owners in the order they first appear; a point's colour is its owner's place here.
        public List<string> Owners()
        {
            var owners = new List<string>();
            foreach (FlowNode node in nodes)
                if (!string.IsNullOrEmpty(node.owner) && !owners.Contains(node.owner)) owners.Add(node.owner);
            return owners;
        }

        // Reads a map, or says why it cannot be shown. A map with a fault in it
        // is refused whole: half a diagram would mislead.
        public static FlowFile Read(string json, out string error)
        {
            error = null;
            FlowFile file;
            try { file = JsonUtility.FromJson<FlowFile>(json); }
            catch (Exception e) { error = "not JSON: " + e.Message; return null; }
            if (file == null) { error = "empty"; return null; }
            if (file.format != Format) { error = "format must be " + Format; return null; }
            if (string.IsNullOrEmpty(file.id) || string.IsNullOrEmpty(file.name)) { error = "id and name are needed"; return null; }
            if (file.sources == null) file.sources = new FlowSource[0];
            if (file.nodes == null) file.nodes = new FlowNode[0];
            if (file.links == null) file.links = new FlowLink[0];
            if (file.steps == null) file.steps = new FlowStep[0];
            if (file.nodes.Length == 0) { error = "no nodes"; return null; }
            if (file.nodes.Length > MostNodes) { error = "more than " + MostNodes + " nodes"; return null; }
            if (file.links.Length > MostLinks) { error = "more than " + MostLinks + " links"; return null; }
            if (file.steps.Length > MostSteps) { error = "more than " + MostSteps + " steps"; return null; }
            if (file.sources.Length > MostSources) { error = "more than " + MostSources + " sources"; return null; }

            var seen = new HashSet<string>();
            foreach (FlowNode node in file.nodes)
            {
                if (node == null || string.IsNullOrEmpty(node.id) || string.IsNullOrEmpty(node.label)) { error = "a node needs an id and a label"; return null; }
                if (!seen.Add(node.id)) { error = "two nodes are called " + node.id; return null; }
                if (Array.IndexOf(Kinds, node.kind) < 0) { error = "node " + node.id + ": unknown kind " + node.kind; return null; }
                if (node.side == null) node.side = "";
                if (node.inside == null) node.inside = "";
                if (node.files == null) node.files = new string[0];
                if (node.inside == file.id) { error = "node " + node.id + ": a point cannot open the map it is on"; return null; }
                if (node.side != "" && node.side != "above" && node.side != "below") { error = "node " + node.id + ": side must be above or below"; return null; }
                if (node.at == null || node.at.Length != 3) { error = "node " + node.id + ": at must be three numbers"; return null; }
                if (!string.IsNullOrEmpty(node.cite) && file.Source(node.cite) == null) { error = "node " + node.id + ": no source called " + node.cite; return null; }
            }
            var joined = new HashSet<string>();
            foreach (FlowLink link in file.links)
            {
                if (link == null || !seen.Contains(link.from) || !seen.Contains(link.to)) { error = "a link joins a node that is not there: " + (link == null ? "?" : Key(link.from, link.to)); return null; }
                if (link.from == link.to) { error = "a link joins " + link.from + " to itself"; return null; }
                if (!joined.Add(Key(link.from, link.to))) { error = "two links join " + Key(link.from, link.to); return null; }
                if (link.kind != "data" && link.kind != "fault") { error = "link " + Key(link.from, link.to) + ": kind must be data or fault"; return null; }
            }
            foreach (FlowStep step in file.steps)
            {
                if (step == null || string.IsNullOrEmpty(step.title)) { error = "a step needs a title"; return null; }
                if (step.nodes == null) step.nodes = new string[0];
                if (step.links == null) step.links = new string[0];
                foreach (string nodeId in step.nodes)
                    if (!seen.Contains(nodeId)) { error = "step \"" + step.title + "\": no node called " + nodeId; return null; }
                foreach (string key in step.links)
                    if (!joined.Contains(key)) { error = "step \"" + step.title + "\": no link " + key; return null; }
                if (!string.IsNullOrEmpty(step.cite) && file.Source(step.cite) == null) { error = "step \"" + step.title + "\": no source called " + step.cite; return null; }
            }
            return file;
        }
    }
}
