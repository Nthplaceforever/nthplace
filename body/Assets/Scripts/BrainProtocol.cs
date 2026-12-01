using System;

namespace Nthplace
{
    // Mirrors docs/protocol.md (version 1). One flat class covers every
    // brain-to-viewer message; fields a message does not use stay empty.
    [Serializable]
    public class BrainMessage
    {
        public string type;      // snapshot | state | output | error | project

        // snapshot
        public int protocol;
        public AgentSnapshot[] agents;

        // state, output, error
        public string agent;

        // state
        public string state;     // idle | working | needs_approval | error | done
        public string detail;
        public Approval[] approvals;
        public long ts;

        // output
        public int entryId;
        public string kind;      // user | agent | thought | tool | system
        public string text;
        public string title;
        public string status;

        // error, project
        public string message;

        // project: the answer to "new_project"
        public bool ok;
        public string name;
        public string path;

        // options (with agent)
        public AgentOption[] options;

        // cache (with agent): how long ago it last replied (-1: never), how long its
        // conversation is kept stored after a reply, and how many tokens it holds
        public int idleSeconds;
        public int keptMinutes;
        public int context;
    }

    // One thing the user can choose for an agent, such as its model.
    [Serializable]
    public class AgentOption
    {
        public string id;        // model | effort | fast
        public string name;
        public string value;     // the current choice
        public string label;     // the text to show for it
        public AgentChoice[] choices;
    }

    [Serializable]
    public class AgentChoice
    {
        public string value;
        public string name;
        public string description;
    }

    [Serializable]
    public class AgentSnapshot
    {
        public string name;
        public string kind;
        public string cwd;
        public string home;      // the repository its own copy was made from, if it has one
        public string state;
        public string detail;
        public Approval[] approvals;
        public OutputEntry[] output;
        public AgentOption[] options;
    }

    [Serializable]
    public class Approval
    {
        public string id;
        public string toolCallId;
        public string title;
        public string toolKind;
        public string input;
        public ApprovalOption[] options;
    }

    [Serializable]
    public class ApprovalOption
    {
        public string optionId;
        public string name;
        public string kind;
    }

    [Serializable]
    public class OutputEntry
    {
        public int id;
        public string kind;
        public string text;
        public string title;
        public string status;
    }
}
