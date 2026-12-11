using System;
using System.Collections.Generic;

namespace DesktopPet.Wpf
{
    /// <summary>
    /// 左键摸头候选池与连点彩蛋管理器：
    /// 陌生/熟悉/亲近各 25 句 + 连点彩蛋 20 句 + 深夜/放歌专属 12 句，并带最近 10 条防复读。
    /// </summary>
    internal sealed class PatReactionPool
    {
        private const int RecentLimit = 10;
        private const double RapidWindowSeconds = 6.0;

        private readonly object syncLock = new object();
        private readonly Queue<string> recentLines = new Queue<string>();
        private readonly Random rng = new Random();
        private DateTime lastPatUtc = DateTime.MinValue;
        private int rapidPatCount;

        private static readonly string[] DistantLines =
        {
            "…嗯？（歪头看了看你）",
            "你好呀…你是？",
            "（有点好奇地打量你）",
            "…可以再摸一次吗？",
            "唔、突然碰过来会吓一跳的…",
            "那个…你的手还挺暖和的。",
            "（悄悄往你那边挪了半步）",
            "刚搬来这里，还不太熟呢…",
            "摸头…是打招呼的意思吗？",
            "（眨了眨眼，没有躲开）",
            "嗯？是在叫我吗？",
            "虽然还有点拘谨，不过并不讨厌哦。",
            "头发…没有被我弄乱吧？",
            "（小声）再多熟悉一点就好了。",
            "你好呀，请多关照…",
            "刚才好像稍微习惯一点了。",
            "（抬头看着你，像是在记你的样子）",
            "轻轻摸的话…我可以接受。",
            "那个，有什么需要我帮忙的吗？",
            "（耳尖微微动了一下）",
            "这就是桌面上的日常吗…挺新鲜的。",
            "你每次点我，我都会记住的哦。",
            "（试探性地朝你挥了挥小手）",
            "唔…好像也没有那么陌生了。",
            "下次再多陪我待一会儿吧。"
        };

        private static readonly string[] NormalLines =
        {
            "摸摸头~ 听歌心情会变好哦 ♪",
            "嘿嘿，今天也要元气满满！",
            "右键我可以开动作轮盘、AI 聊天或番茄钟~",
            "节奏不错，一起摇起来！",
            "嗯嗯，被你这么一摸，精神都回来了！",
            "忙完这一段记得喝口水哦。",
            "今天在电脑前忙什么呢？",
            "（顺势蹭了蹭你的鼠标指针）",
            "有我在桌面陪着，应该没那么无聊吧？",
            "想摸鱼的时候随时找我搭话！",
            "刚才差点打盹了，还好被你点醒啦。",
            "你的手速还挺轻快的嘛～",
            "电量恢复 20%！继续加油！",
            "桌面上的风景看久了，还是有人陪更好。",
            "要不要开一轮番茄钟？我给你守着时间。",
            "喂食面板里有不少好吃的，有空可以去看看哦～",
            "嘿嘿，被注意到的感觉真好。",
            "就算只是随手点一下，我也很开心。",
            "（开心地晃了晃脑袋）",
            "感觉今天我们的默契又多了一点呢。",
            "如果累了的话，就看看我发会儿呆吧。",
            "桌面小管家随时待命中！",
            "刚刚那一下摸得刚刚好～",
            "心情指数悄悄上升中 ♪",
            "有喜欢的歌也可以放出来一起听呀。"
        };

        private static readonly string[] CloseLines =
        {
            "嘿嘿…最喜欢被你摸了",
            "再摸一会儿也可以哦 ♪",
            "今天也要一直陪着我",
            "（安心地眯起眼睛）嗯…好舒服。",
            "只要你在电脑前，我就会一直守在这里。",
            "别停呀，再多摸两下嘛～",
            "被你摸头已经成为每天最期待的事了。",
            "（轻轻靠向你这边）贴贴～",
            "不管你在忙什么，我永远站在你这边哦。",
            "感觉只要被你碰一下，什么烦恼都没了。",
            "嘿嘿，我的头顶是你的专属位置啦。",
            "你一回来点我，我就知道你忙完啦。",
            "要是一直这样待在一起就好了呢。",
            "（小声哼起了不知名的调子 ♪）",
            "今天也是超级喜欢你的一天！",
            "鼠标停在我头上的时候，心跳都变轻快了。",
            "不许忘了给我喂小零食哦，不然会撒娇的～",
            "就算什么话都不说，这样陪着也很安心。",
            "（开心地原地蹦了一下）",
            "全世界最好的主人…才、才没有拍马屁呢！",
            "手暖暖的，再多待一秒好不好？",
            "我已经完全记住你的节奏啦。",
            "累了就靠过来休息吧，我一直都在。",
            "能待在你的桌面上，真是太好了。",
            "下次不许太久不理我哦，约定好了！"
        };

        private static readonly string[] RapidMidLines =
        {
            "哇，连环摸头攻击！",
            "等、等一下，头发都要被你揉乱啦！",
            "怎么突然这么黏人呀～",
            "连续摸这么多下，是遇到什么好事了吗？",
            "唔哇，头顶要冒热气啦！",
            "好啦好啦，接收到你的想念了～",
            "手速这么快，是在拿我当解压捏捏乐吗！",
            "（被摸得晕乎乎地晃了晃）",
            "连击 ×5 达成！不过还挺受用的嘿嘿。",
            "慢一点摸嘛，我又不会跑掉～"
        };

        private static readonly string[] RapidHighLines =
        {
            "已经数不清被摸第几下了，电量直接充满！",
            "再摸下去我就要变成毛茸茸的团子了…",
            "好啦好啦，知道你最喜欢我了 ♪",
            "投降投降！头顶已经完全被你占领啦！",
            "你到底有多喜欢戳我呀，手指不酸吗？",
            "触发隐藏成就：无限摸头大师！",
            "（放弃抵抗，直接乖乖趴着让你摸）",
            "被摸到飘起来了……要飞出屏幕外啦！",
            "哼哼，看在你这么热情的份上，今天特许无限续杯！",
            "超级大满足！感觉今天能一口气陪你到天黑～"
        };

        private static readonly string[] LateNightLines =
        {
            "夜深啦，摸完我就要去睡觉哦，不许熬夜。",
            "这么晚了还在电脑前呀？我陪你，但别太累了。",
            "深夜摸头限定：给你加一点防困小魔法 ✨",
            "快去休息吧，明天我也会在桌面上等你的。",
            "（打了个小哈欠）你也该早点睡啦…",
            "夜猫子拍档上线！不过还是早睡对身体好哦。"
        };

        private static readonly string[] MusicPlayingLines =
        {
            "跟着这首歌的节拍摸头，莫名很带感呢 ♪",
            "一边听歌一边被摸头，双倍快乐！",
            "（踩着鼓点轻轻摇晃）这首不错哦~",
            "音乐一响起来，整个桌面都变温柔了。",
            "这首歌的氛围和现在刚刚好呢 ♪",
            "节奏点卡得真准，再来一下！"
        };

        public string Pick(double intensity, bool isMusicPlaying, out int rapidCount)
        {
            DateTime nowUtc = DateTime.UtcNow;
            int hour = DateTime.Now.Hour;

            lock (syncLock)
            {
                if ((nowUtc - lastPatUtc).TotalSeconds <= RapidWindowSeconds)
                    rapidPatCount++;
                else
                    rapidPatCount = 1;
                lastPatUtc = nowUtc;
                rapidCount = rapidPatCount;

                string[] pool;
                if (rapidCount >= 10)
                {
                    pool = RapidHighLines;
                }
                else if (rapidCount >= 5)
                {
                    pool = RapidMidLines;
                }
                else if ((hour >= 23 || hour < 5) && rng.NextDouble() < 0.35)
                {
                    pool = LateNightLines;
                }
                else if (isMusicPlaying && rng.NextDouble() < 0.30)
                {
                    pool = MusicPlayingLines;
                }
                else if (intensity < 0.35)
                {
                    pool = DistantLines;
                }
                else if (intensity > 0.70)
                {
                    pool = CloseLines;
                }
                else
                {
                    pool = NormalLines;
                }

                return PickNonRepeatingUnlocked(pool);
            }
        }

        private string PickNonRepeatingUnlocked(string[] candidates)
        {
            var available = new List<string>(candidates.Length);
            foreach (var line in candidates)
            {
                if (!recentLines.Contains(line))
                    available.Add(line);
            }

            string picked = available.Count > 0
                ? available[rng.Next(available.Count)]
                : candidates[rng.Next(candidates.Length)];

            recentLines.Enqueue(picked);
            while (recentLines.Count > RecentLimit)
                recentLines.Dequeue();
            return picked;
        }
    }
}
