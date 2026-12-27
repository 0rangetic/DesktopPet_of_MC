using System;
using System.Collections.Generic;

namespace DesktopPet.Wpf
{
    /// <summary>
    /// 未配置 AI API Key 时的内置离线陪伴聊天回退器。
    /// 支持时段感知、番茄钟/好感上下文回应，以及最近 4 条防复读轮换。
    /// </summary>
    internal sealed class OfflineChatResponder
    {
        private const int RecentLimit = 4;
        private readonly object syncLock = new object();
        private readonly Queue<string> recentReplies = new Queue<string>();
        private readonly Random rng = new Random();
        private bool shownOfflineHint;

        public string Reply(
            string userMessage,
            PomodoroStateSnapshot pomodoroSnap,
            string bondContext,
            string listeningSummary = null)
        {
            string msg = (userMessage ?? "").Trim();
            string lower = msg.ToLowerInvariant();
            int hour = DateTime.Now.Hour;
            string reply;

            if (ContainsAny(lower, "晚安", "睡了", "睡觉", "好梦"))
            {
                reply = PickNonRepeating(new[]
                {
                    "晚安啦，今天也辛苦了，早点休息做个好梦～",
                    "去睡吧去睡吧，我就在桌面上安静守着你，明天见！",
                    "晚安～把电脑里的事暂时放一放，好好睡一觉。"
                });
            }
            else if (ContainsAny(lower, "早安", "早上好", "早啊", "中午好", "下午好", "晚上好", "你好", "在吗", "嗨", "hello", "hi"))
            {
                reply = PickGreetingByHour(hour);
            }
            else if (ContainsAny(lower, "累", "困", "好烦", "不想干", "摸鱼", "撑不住", "休息"))
            {
                reply = PickNonRepeating(new[]
                {
                    "累了就稍微歇一会儿吧，站起来喝口水、伸个懒腰再回来～",
                    "电量不足啦？可以开个短一点的番茄钟，先喘口气也不错。",
                    "摸一会儿鱼也没关系，我陪你在桌面发会儿呆！"
                });
            }
            else if (ContainsAny(lower, "难过", "伤心", "焦虑", "压力", "哭", "emo"))
            {
                reply = PickNonRepeating(new[]
                {
                    "抱抱你……就算现在有点难受，我也会一直待在桌面上陪着你的。",
                    "深呼吸一下，不用把所有事都一次扛完，慢慢来就好。",
                    "心情低落的时候，放首喜欢的歌或者摸摸我的头吧，我会乖乖陪着你。"
                });
            }
            else if (ContainsAny(lower, "开心", "高兴", "可爱", "喜欢", "爱", "抱抱", "贴贴", "辛苦", "谢谢", "棒"))
            {
                reply = PickNonRepeating(new[]
                {
                    "嘿嘿，听到你这么说我也超开心的！贴贴～",
                    "能帮上一点小忙就太好啦，接下来也一起加油吧！",
                    "被夸得有点不好意思了……那我再多晃两下脑袋给你看！"
                });
            }
            else if (ContainsAny(lower, "听歌", "什么歌", "这首歌", "音乐", "歌词", "好听"))
            {
                if (!string.IsNullOrWhiteSpace(listeningSummary))
                {
                    reply = PickNonRepeating(new[]
                    {
                        "我听到啦，" + listeningSummary + "～",
                        listeningSummary + "，有喜欢的声音陪着真不错！"
                    });
                }
                else
                {
                    reply = PickNonRepeating(new[]
                    {
                        "如果开着系统音频律动，只要有声音我就能跟着节拍动起来哦～",
                        "放点喜欢的 BGM 吧，我会跟着声音节奏一起陪你的！"
                    });
                }
            }
            else if (ContainsAny(lower, "番茄", "专注", "计时", "还剩多久", "倒计时"))
            {
                reply = BuildPomodoroReply(pomodoroSnap);
            }
            else if (ContainsAny(lower, "饿", "吃", "好感", "状态", "亲密", "心情"))
            {
                reply = BuildStatusReply(bondContext);
            }
            else
            {
                reply = BuildFallbackReply(hour);
            }

            return MaybeAppendHint(reply);
        }

        private string PickGreetingByHour(int hour)
        {
            if (hour >= 5 && hour < 11)
            {
                return PickNonRepeating(new[]
                {
                    "早安呀！新的一天开始啦，今天也要元气满满哦～",
                    "早上好！我已经在桌面上就位了，今天打算先做什么呢？"
                });
            }
            if (hour >= 11 && hour < 18)
            {
                return PickNonRepeating(new[]
                {
                    "嗨，我一直都在哦！忙里偷闲来跟我说说话吗？",
                    "下午好呀，有我在桌面陪着，干活应该不会太无聊吧～"
                });
            }
            if (hour >= 18 && hour < 23)
            {
                return PickNonRepeating(new[]
                {
                    "晚上好！忙了一天，今晚可以稍微放松一下啦～",
                    "在的在的！晚上点盏小灯，我陪你听歌或发呆都行。"
                });
            }
            return PickNonRepeating(new[]
            {
                "夜深啦……还没睡吗？我陪着你，不过也要注意早点休息哦。",
                "深夜模式上线！别太熬夜啦，累了就早点去睡。"
            });
        }

        private string BuildPomodoroReply(PomodoroStateSnapshot pomodoroSnap)
        {
            if (pomodoroSnap != null && pomodoroSnap.Phase != PomodoroPhase.Idle)
            {
                string capsule = string.IsNullOrWhiteSpace(pomodoroSnap.CapsuleText)
                    ? "正在计时中"
                    : pomodoroSnap.CapsuleText;
                return PickNonRepeating(new[]
                {
                    "当前番茄钟状态：" + capsule + "，我安安静静陪你把这段走完～",
                    "看了一眼计时器：" + capsule + "。稳住节奏，我在这儿守着！"
                });
            }
            return PickNonRepeating(new[]
            {
                "现在还没有开启番茄钟哦，右键我的菜单就能随时开始一轮专注～",
                "番茄钟目前是空闲状态，想进入专注的话随时点一下就能开跑！"
            });
        }

        private string BuildStatusReply(string bondContext)
        {
            if (!string.IsNullOrWhiteSpace(bondContext))
            {
                string brief = bondContext.Trim();
                if (brief.Length > 60) brief = brief.Substring(0, 60) + "…";
                return PickNonRepeating(new[]
                {
                    "我这边状态很好呀！（" + brief + "）随时可以喂我吃点小零食～",
                    "放心，我精神着呢！顺便悄悄看了一眼：" + brief
                });
            }
            return PickNonRepeating(new[]
            {
                "我今天状态超棒的！右键喂食面板还能给我投喂好吃的哦～",
                "精神满满地在桌面上待命中，随时可以找我贴贴或投喂！"
            });
        }

        private string BuildFallbackReply(int hour)
        {
            if (hour >= 23 || hour < 5)
            {
                return PickNonRepeating(new[]
                {
                    "嗯嗯，我在听呢～这么晚了也别太拼，记得照顾好自己。",
                    "收到！夜深了有我在桌面上陪你，不会孤单的。",
                    "我在哦，虽然离线状态下只会简单接话，但一直都在陪着你～"
                });
            }
            return PickNonRepeating(new[]
            {
                "嗯嗯，我在听呢！有我在桌面上陪你，继续安心做自己的事吧～",
                "收到！虽然现在是离线模式，不过摸摸头、听歌律动和番茄钟我都随时在线哦。",
                "好呀，我在桌面上乖乖待着，随时欢迎再来找我搭话～",
                "听到了哦！如果正好在放歌或开番茄钟，我也会一起陪着你的。"
            });
        }

        private string PickNonRepeating(string[] candidates)
        {
            if (candidates == null || candidates.Length == 0) return "";
            lock (syncLock)
            {
                var available = new List<string>(candidates.Length);
                foreach (var c in candidates)
                {
                    if (!recentReplies.Contains(c))
                        available.Add(c);
                }

                string picked = available.Count > 0
                    ? available[rng.Next(available.Count)]
                    : candidates[rng.Next(candidates.Length)];

                recentReplies.Enqueue(picked);
                while (recentReplies.Count > RecentLimit)
                    recentReplies.Dequeue();
                return picked;
            }
        }

        private string MaybeAppendHint(string text)
        {
            lock (syncLock)
            {
                if (shownOfflineHint) return text;
                shownOfflineHint = true;
            }
            return text + "\n（离线模式 · 配置 API Key 可解锁完整 AI）";
        }

        private static bool ContainsAny(string text, params string[] keywords)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (var kw in keywords)
            {
                if (text.Contains(kw)) return true;
            }
            return false;
        }
    }
}
