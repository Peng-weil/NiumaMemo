using System;
using System.Text.RegularExpressions;

namespace LightNote
{
    // Interpret only the routing clause. The task text still belongs to the
    // date/intent recognizer, and previews must never mutate the project list.
    internal sealed class ProjectPhrase
    {
        internal string Name, Body = "", Error, SuggestedName;
        internal bool Create;

        const string Polite = @"^(?:(?:请|麻烦|劳烦)你?\s*)?(?:(?:帮我|给我|为我|替我|帮忙)\s*)?";
        const string Part = @"[^，,。；;：:！!？?\r\n]";
        const string QuotedName = @"(?:「[^」]*」|“[^”]*”|‘[^’]*’|『[^』]*』|""[^""]*""|《[^》]*》|【[^】]*】)";
        const string NamePart = @"(?<name>" + QuotedName + @"(?:\s*的)?\s*|" + Part + @"*?)";
        const string RouteName = @"(?<name>" + QuotedName + @"(?:\s*项目)?\s*|" + Part + @"*?)";
        const string TaskVerb = @"(?:添加|新增|新建|创建|建|加|记下|记)";
        const string TaskNoun = @"(?:任务|待办(?:事项)?)";
        const string AddTask = TaskVerb + @"\s*(?:一?[个条项]\s*)?" + TaskNoun;
        const string AddPlan = @"(?:新建|创建|添加)?(?:一个|一条|个)?(?:分阶段任务|阶段性任务|分阶段计划)";
        const string Join = @"(?:并且|并|然后|再|同时|顺便|帮我|请)\s*";
        const string Action = "(?:" + AddTask + "|" + AddPlan + ")";
        const string Task = @"(?:" + Join + @")?" + Action;
        // Recognize a directly attached task without consuming any of it.
        // Resolve strips the command once, preserving dates, punctuation and plans.
        const string Direct = @"(?<direct>(?=" + Task + @"))";
        const string Separator = @"(?:[，,。；;：:！!]\s*|$)";
        const string NameCue = @"(?:名(?:字|称)?(?:为|是|就?叫)|就?叫(?:做|作)?|取名为?|命名为)";
        const string One = @"(?:一个|个(?!人|性|体|税|案|别))";
        static readonly Regex NewProject = Pattern(Polite + @"(?:新建|创建|建立|(?:建|新设)(?=一?个|项目)|添加|新增|另建|设立)\s*" + One + @"?\s*");
        static readonly Regex Named = Pattern(@"^项目(?:\s*(?:[，,]\s*(?:项目)?)?(?:" + NameCue +
            @"\s*[：:]?|(?:名|名称|名字)?[：:])|\s+|(?=[「“‘『""《【]))\s*");
        static readonly Regex Introduce = Pattern("^" + NameCue + @"\s*[：:]?\s*");
        static readonly Regex Suffix = Pattern("^" + NamePart + @"项目\s*(?:" + Separator + "|" + Direct + ")");
        // A named task needs a separate, nonempty body. A title ending in
        // “任务” alone is never a request to create a project.
        static readonly Regex TaskHeader = Pattern(Polite + @"(?:新建|创建|添加|新增|记下|[建加记](?=一?[个条项]))\s*" +
            @"(?:" + One + @"|一[条项]|[条项](?=" + TaskNoun + @"))?\s*" +
            @"(?<name>" + QuotedName + @"(?:\s*项目)?(?:\s*的)?\s*|" + Part + @"{0,40}?)" + TaskNoun + @"\s*[，,：:；;]\s*");
        static readonly Regex TaskModifier = Pattern(@"(?:阶段性?|长期|短期|临时|日常|常规|普通|重复|定期|每日|每天|每周|每月|工作日|" +
            @"一次性|定时|周期性?|紧急|重要|优先级|待办|任务|便签|笔记|未分类|全部)$");
        static readonly Regex NewName = Pattern("^" + RouteName + "(?:" + Separator + "|(?=" + Join + Action + @")|(?<=项目)" + Direct + ")");
        static readonly Regex Switch = Pattern(Polite + @"(?:切换到|切到|进入|打开|选择|切换至|切至|选中)\s*");
        const string Route = Polite + @"(?:在|给|为|往|向)\s*";
        static readonly Regex Assign = Pattern(Route + @"(?:项目\s*(?<name>" + QuotedName + @")|" + NamePart +
            @"项目)(?:下|里|中|内)?\s*(?:[，,：:]\s*|" + Direct + ")");
        static readonly Regex AssignKnown = Pattern(Route + NamePart + Direct);
        static readonly Regex TaskPrefix = Pattern(@"^(?:(?:" + Join + @")?" + AddTask +
            @"\s*[，,：:]?|" + TaskNoun + @"\s*[：:]|" + Join + "(?=" + AddPlan + @"))\s*");
        static readonly Regex BarePrefix = Pattern("^" + TaskVerb + TaskNoun + "$");
        static readonly Regex EmptyBody = Pattern(@"^[，,。；;：:！!？?\s]*$");
        static readonly Regex ShortForm = Pattern("^" + RouteName + @"(?:[：:]|(?<=项目)[，,；;])\s*");
        static readonly Regex Quoted = Pattern("^(?<quoted>" + QuotedName + @")(?:\s*项目)?$");
        static readonly Regex NotName = Pattern(@"^(?:[0-9一二两三四五六七八九十几多]+[个条项张篇]|一批|这个$|那个$|这些$|那些$|" +
            @"[条项张篇]?(?:任务|待办|便签|笔记|分阶段任务|阶段性任务|分阶段计划))|[、？?]");

        static Regex Pattern(string expression)
        {
            return new Regex(expression, RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, TimeSpan.FromMilliseconds(100));
        }

        internal static ProjectPhrase Parse(string text, NoteStore store)
        {
            if (store == null || String.IsNullOrWhiteSpace(text) || text.Length > 3000 ||
                text.IndexOfAny(new[] { '\r', '\n' }) >= 0) return null;
            text = text.Trim();
            Match start = NewProject.Match(text);
            if (start.Success)
            {
                string tail = text.Substring(start.Length);
                Match named = Named.Match(tail);
                Match intro = Introduce.Match(tail);
                tail = tail.Substring(named.Success ? named.Length : intro.Length);
                var m = (named.Success ? NewName : Suffix).Match(tail);
                if (!m.Success) return null;
                string name = m.Groups["name"].Value.Trim();
                // “的” belongs to the grammar only in “名为 X 的项目”.
                // Never trim that character off a plain name such as “目的”.
                if (name.EndsWith("的", StringComparison.Ordinal))
                {
                    string stem = name.Substring(0, name.Length - 1).TrimEnd();
                    if (intro.Success || Quoted.IsMatch(stem)) name = stem;
                }
                if (!named.Success && !intro.Success && (name.StartsWith("项目", StringComparison.Ordinal) ||
                    (!Quoted.IsMatch(name) && NotName.IsMatch(name)))) return null;
                return Resolve(store, name, tail.Substring(m.Length), true, false, m.Groups["direct"].Success);
            }

            Match change = Switch.Match(text);
            if (change.Success)
            {
                string tail = text.Substring(change.Length);
                Match named = Named.Match(tail);
                if (named.Success) tail = tail.Substring(named.Length);
                var m = NewName.Match(tail);
                if (!m.Success) return null;
                string name = m.Groups["name"].Value.Trim();
                if (name.StartsWith("便签", StringComparison.Ordinal)) return null;
                return Resolve(store, name, tail.Substring(m.Length), false,
                    !named.Success && !name.EndsWith("项目", StringComparison.Ordinal), m.Groups["direct"].Success);
            }
            Match assign = Assign.Match(text);
            if (assign.Success)
            {
                string body = text.Substring(assign.Length);
                if (EmptyBody.IsMatch(body)) return new ProjectPhrase { Error = "请补充任务内容。" };
                return Resolve(store, assign.Groups["name"].Value.TrimEnd() + "项目", body, false,
                    !TaskPrefix.IsMatch(body) && !assign.Groups["direct"].Success, assign.Groups["direct"].Success);
            }
            Match known = AssignKnown.Match(text);
            if (known.Success)
                return Resolve(store, known.Groups["name"].Value, text.Substring(known.Length), false, true, true);
            // A plain prefix like "设计：…" is a route only if it resolves to
            // an existing project. Never infer a new project from a mention.
            Match label = ShortForm.Match(text);
            if (!label.Success || label.Length == text.Length) return null;
            return Resolve(store, label.Groups["name"].Value, text.Substring(label.Length), false, true);
        }

        // Extracting the work and choosing its destination are independent.
        // An unknown name here is only an option in the confirmation form.
        internal static ProjectPhrase ParseTaskHeader(NoteStore store, string text)
        {
            if (store == null || text.IndexOfAny(new[] { '\r', '\n' }) >= 0) return null;
            var header = TaskHeader.Match(text);
            if (!header.Success) return null;
            string body = text.Substring(header.Length);
            if (EmptyBody.IsMatch(body)) return null;
            string name = header.Groups["name"].Value.Trim();
            if (name.Length == 0) return new ProjectPhrase { Body = body };
            if (name == "分阶段" || name == "阶段性") return null;

            if (InputWorkflow.FindProject(store, name) != null)
                return Resolve(store, name, body, false, true);
            if (name.EndsWith("的", StringComparison.Ordinal)) name = name.Substring(0, name.Length - 1).TrimEnd();
            var known = Resolve(store, name, body, false, true);
            if (known != null) return known;
            if (name.EndsWith("项目", StringComparison.Ordinal)) name = name.Substring(0, name.Length - 2).TrimEnd();
            var quote = Quoted.Match(name);
            if (quote.Success) name = name.Substring(1, name.Length - 2).Trim();
            else if (NotName.IsMatch(name) || TaskModifier.IsMatch(name) ||
                LocalTaskParser.HasTimeHint(name) || LocalTaskParser.ProtectedText(name) ||
                name.IndexOfAny("「」“”‘’『』\"《》【】".ToCharArray()) >= 0) return null;
            return new ProjectPhrase { Body = body, SuggestedName = name };
        }

        static ProjectPhrase Resolve(NoteStore store, string raw, string body, bool create, bool implicitRoute, bool explicitTask = false)
        {
            string name = raw.Trim();
            var quote = Quoted.Match(name);
            if (quote.Success)
            {
                string quoted = quote.Groups["quoted"].Value;
                name = quoted.Substring(1, quoted.Length - 2).Trim();
            }
            else if (name.IndexOfAny("「」“”‘’『』\"《》【】".ToCharArray()) >= 0)
                return implicitRoute ? null : new ProjectPhrase { Error = "请检查项目名称两侧的引号。" };
            var existing = InputWorkflow.FindProject(store, name, quote.Success);
            if (existing == null && !create)
                return implicitRoute ? null : new ProjectPhrase { Error = "找不到项目「" + name + "」，请核对名称或先新建项目。" };
            try
            {
                name = existing != null ? existing.Name : Project.Validate(store, null, name, 0);
            }
            catch (ArgumentException ex) { return new ProjectPhrase { Error = ex.Message }; }
            body = body.Trim();
            Match prefix = TaskPrefix.Match(body);
            if (prefix.Success)
            {
                string remainder = body.Substring(prefix.Length);
                if (EmptyBody.IsMatch(remainder)) return new ProjectPhrase { Error = "请在任务后写下具体内容。" };
                // Preserve ordinary titles such as "新建任务清单" after a project label.
                if (explicitTask || !BarePrefix.IsMatch(prefix.Value)) body = remainder;
            }
            return new ProjectPhrase { Name = name, Body = body, Create = existing == null };
        }
    }
}
