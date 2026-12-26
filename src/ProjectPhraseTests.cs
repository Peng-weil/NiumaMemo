using System;
using System.Linq;

namespace LightNote
{
    internal static class ProjectPhraseTests
    {
        internal static void Run(Action<bool,string> check)
        {
            var store = new NoteStore();
            store.Projects.Add(new Project { Name = "展览" });
            store.Projects.Add(new Project { Name = "Atlas" });
            store.Projects.Add(new Project { Name = "采购项目" });
            Func<string,ProjectPhrase> parse = s => ProjectPhrase.Parse(s, store) ?? ProjectPhrase.ParseTaskHeader(store, s);
            Func<string,string,string,bool,bool> matches = (input, name, body, create) => {
                var phrase = parse(input);
                return phrase != null && phrase.Error == null && phrase.Name == name &&
                    phrase.Body == body && phrase.Create == create;
            };
            check(matches("请帮我新建一个布展项目，年前尽量完成首轮校对", "布展", "年前尽量完成首轮校对", true) &&
                matches("创建项目：夏季展览，明天交资料", "夏季展览", "明天交资料", true) &&
                matches("新建项目叫「场地 A」", "场地 A", "", true) &&
                matches("建个项目，叫布置，确认展台", "布置", "确认展台", true) &&
                matches("新建资料项目", "资料", "", true) &&
                matches("创建一个名为展柜的项目。", "展柜", "", true),
                "新建项目可单独执行或连同任务录入，保留任务中的时间、意向和数量");
            check(matches("新建一个会务项目，尽量", "会务", "尽量", true) &&
                matches("麻烦你帮我建一个叫作“外场：A”的项目，然后新增一条待办：周三 14:00 取样，不要封箱。", "外场：A", "周三 14:00 取样，不要封箱。", true) &&
                matches("新建项目名称：布置 A；任务：核对图纸", "布置 A", "核对图纸", true) &&
                matches("创建一个项目，项目名称叫样品，帮我添加任务：周一送样", "样品", "周一送样", true) &&
                matches("建立一个名叫「演示，乙组」的项目！", "演示，乙组", "", true) &&
                matches("新建个人项目", "个人", "", true) && matches("新建目的项目", "目的", "", true),
                "识别口语、完整项目名和引号内的标点，保留尚未写完的任务及详细要求");
            check(matches("新建一个 atlas 项目，发 3 张图", "Atlas", "发 3 张图", false) &&
                matches("新建采购项目", "采购项目", "", false) &&
                matches("切换到展览项目", "展览", "", false) &&
                matches("切换到采购项目", "采购项目", "", false) &&
                matches("切换到「展览」项目", "展览", "", false) &&
                matches("展览项目，明天交初稿", "展览", "明天交初稿", false),
                "已存在项目保留原有拼写，兼容项目名称本身含有「项目」的情况");
            check(matches("在展览项目下添加任务下周四核对样稿", "展览", "下周四核对样稿", false) &&
                matches("给展览项目加个任务：周三 14:00 开会", "展览", "周三 14:00 开会", false) &&
                matches("展览：整理清单，不要附图", "展览", "整理清单，不要附图", false) &&
                matches("展览：新建任务清单", "展览", "新建任务清单", false) &&
                matches("Atlas: 修订 2.0 方案", "Atlas", "修订 2.0 方案", false),
                "项目指令与简称只移除路由前缀，原有否定词、标点和时间不变");
            check(matches("给 Atlas 加一条待办：明天核对", "Atlas", "明天核对", false) &&
                matches("在项目「展览」里添加任务：校对", "展览", "校对", false) &&
                matches("切换到项目：采购", "采购项目", "", false) &&
                matches("新建服装项目并添加任务：周五确认尺码", "服装", "周五确认尺码", true) &&
                matches("在展览项目下新建一个分阶段任务：校对；排版", "展览", "新建一个分阶段任务：校对；排版", false) &&
                matches("新建服装项目并添加分阶段任务：裁剪；试穿", "服装", "添加分阶段任务：裁剪；试穿", true),
                "可向已有项目直接添加任务，阶段任务留给相应编辑器继续处理");
            check(matches("新建一个校样任务，尽量年前完成复核（试样K7）", null, "尽量年前完成复核（试样K7）", false) &&
                matches("请帮我创建一条「东厅，A」待办：年底前布展", null, "年底前布展", false) &&
                matches("新增一项展览的任务，确认展位", "展览", "确认展位", false) &&
                matches("建个采购任务: 明天核对", "采购项目", "明天核对", false) &&
                parse("新建一个条码任务，核对清单").SuggestedName == "条码" &&
                parse("新建一个项目组任务，分发文件").SuggestedName == "项目组" &&
                matches("新建一个展览项目的任务，明天布展", "展览", "明天布展", false) &&
                matches("新建一个任务，明天布展", null, "明天布展", false),
                "任务或待办前可写项目简称，用正文分隔符确定边界，无项目名则沿用手选");
            check(new[] { "新建任务清单，明天检查", "新建一个展览任务", "新建一个校样任务，。", "创建一条明天的任务，复核",
                "新建一个紧急任务，联系场馆", "新建一个每周任务，检查灯光", "新建一个分阶段任务，周五完成布展",
                "新建一个阶段性任务，周五完成布展", "明天新建一个校样任务，印刷", "不要新建校样任务，原样保留",
                "新建两个校样任务，复核", "新建一张便签，写下任务" }.All(s => parse(s) == null) &&
                !parse("添加一个下载任务，周五检查").Create,
                "任务名、时间和类型、未写完的任务以及其他操作不会被当作新项目");
            check(new[] { "新建一个项目方案", "研究展览项目", "不要创建布展项目", "把展览项目改名为活动",
                "新建项目文件，核对版本", "备注：场地备选", "展览项目经理开会", "拆分展览项目，明天定稿", "建设示范项目", "新建两个项目",
                "请将展览项目移到首页", "在展览项目下修改原任务", "明天 08:30 到现场", "新建一条任务核对展览项目",
                "新建一张便签名为样品项目", "新增两个试验项目", "新建甲、乙项目", "创建春季项目？", "给同事加个任务：确认" }.All(s => parse(s) == null),
                "普通任务、否定和修改指令不会触发创建或切换项目");
            check(new[] { "新建项目", "创建未分类项目", "创建" + new string('字', 25) + "项目，交稿",
                "切换到未知项目", "在未知项目下添加任务打样", "给展览项目加个任务", "新建会务项目并添加任务", "在展览项目下，",
                "新建一个「样品项目，核对资料", "创建项目「」", "新建会务项目，然后添加一条待办。" }.All(s => {
                    var p = parse(s); return p != null && !String.IsNullOrEmpty(p.Error);
                }) && store.Projects.Count == 3 && store.PlannerTasks.Count == 0,
                "未命名、保留名、过长、项目不存在或未写任务时给出提示，预览不写入数据");
            check(matches("新建「采购」项目", "采购", "", true) && matches("新建「采购项目」项目", "采购项目", "", false),
                "引号内项目名称按原样查找，避免把新名称错误归并到有后缀的项目");
            store.Projects.Add(new Project { Name = "采购" });
            store.Projects.Add(new Project { Name = "分阶段" });
            check(parse("新建一个分阶段任务，明天布展") == null &&
                matches("新建一个「分阶段」任务，明天布展", "分阶段", "明天布展", false),
                "同名项目不抢占分阶段指令，引号可明确指定项目");
            store.Projects.Add(new Project { Name = "展区，东" });
            check(matches("采购：核对规格", "采购", "核对规格", false) &&
                matches("在采购项目下添加任务：检查库存", "采购项目", "检查库存", false) &&
                matches("给「采购」项目添加任务：保存图纸", "采购", "保存图纸", false) &&
                matches("切换到「展区，东」项目", "展区，东", "", false),
                "简称和全名共存时优先精确匹配，使用引号可指定含标点的完整名称");
            check(new[] { "切换到全部项目。", "返回全部。", "请切换至所有项目！" }
                .Select(s => InputWorkflow.Read(new TaskDraft { Text = s }, store, null))
                .All(flow => flow.Error == null && flow.Intent != null && flow.Intent.Action == "all"),
                "带句末标点返回全部，不把全部项目当作项目名");
        }
    }
}
