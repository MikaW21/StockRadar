using System;
using System.Collections.Generic;

namespace StockRadar
{
    public class Stock
    {
        public string Symbol;
        public DateTime QuoteTime;
        public bool Unavailable;
        public List<TimedPrice> Samples = new List<TimedPrice>();
        public string Code, Name, Sector;
        public double Price, PreviousClose, VolumeRatio, Change, Delta, High, Low;
        public List<double> Points = new List<double>(120);
        public bool Watched;
    }

    public class Signal
    {
        public Stock Stock;
        public DateTime Time;
        public string Kind, Detail;
        public double Price, Change;
    }

    public class Rule
    {
        public string Name, Unit;
        public double Threshold;
        public bool Enabled;
    }

    // 无网络、计时器或系统时间依赖。相同的操作和时间序列可以重放同一段模拟行情。
    public class Engine
    {
        public List<Stock> Stocks = new List<Stock>();
        public List<Rule> Rules = DefaultRules();
        public static List<Rule> DefaultRules()
        {
            return new List<Rule> {
                new Rule { Name = "快速拉升", Unit = "%", Threshold = 1.5, Enabled = true },
                new Rule { Name = "快速下跌", Unit = "%", Threshold = 1.5, Enabled = true },
                new Rule { Name = "异常放量", Unit = "倍", Threshold = 2.5, Enabled = true },
                new Rule { Name = "涨幅突破", Unit = "%", Threshold = 5.0, Enabled = true }
            };
        }

        private class State
        {
            public readonly bool[] Active = new bool[4];
            public readonly DateTime?[] LastAlert = new DateTime?[4];
        }

        private readonly Dictionary<Stock, State> states = new Dictionary<Stock, State>();
        private readonly Random random = new Random(10427);
        private int ticksToEvent = 11;

        public Engine()
        {
            // 编号和名称仅供演示。最后一列为初始涨跌幅。
            Add("云岚科技", "半导体", 36.85, 3.28);
            Add("澄海能源", "新能源", 18.92, -1.46);
            Add("星禾智造", "机器人", 52.08, 2.13);
            Add("青屿医药", "医药", 27.55, -2.08);
            Add("松原光电", "光学", 45.19, 4.36);
            Add("远澜通信", "通信", 13.69, 0.65);
            Add("北辰新材", "新材料", 21.07, -0.83);
            Add("知夏食品", "消费", 9.63, 1.85);
            Add("蓝湾电气", "电力", 14.39, -3.02);
            Add("棠溪软件", "软件", 68.34, 1.14);
            Add("川岭精工", "机械", 17.87, -0.45);
            Add("元栖电子", "电子", 37.44, 3.77);
            Add("银帆重工", "机械", 8.91, 1.28);
            Add("溪桥物流", "物流", 12.74, -1.36);
            Add("沐原智联", "通信", 32.96, 2.71);
            Add("林谷生物", "医药", 44.52, -3.71);
            Add("清梧家居", "消费", 16.75, 0.83);
            Add("丰岩矿业", "有色金属", 11.62, -2.15);
            Add("鸿岚航空", "航空", 23.39, 1.96);
            Add("杉野农业", "农业", 11.20, -0.93);
            Add("朗川汽车", "汽车", 31.82, 3.16);
            Add("铭屿传媒", "传媒", 7.48, -1.05);
            Add("镜湾光学", "光学", 58.16, 0.44);
            Add("霁云数据", "软件", 65.21, 2.96);
            Add("星湾电池", "新能源", 28.37, -0.51);
            Add("百帆航运", "航运", 10.49, 1.42);
            Add("澄月化工", "化工", 14.78, -2.57);
            Add("雁丘文旅", "旅游", 19.10, 4.19);
            Add("森桥环保", "环保", 12.15, -1.65);
            Add("洛河智芯", "半导体", 89.25, 2.44);
        }

        private void Add(string name, string sector, double close, double change)
        {
            Stock stock = new Stock
            {
                Code = (990001 + Stocks.Count).ToString(),
                Name = name, Sector = sector, Watched = Stocks.Count < 8,
                PreviousClose = close, Low = double.MaxValue
            };
            // 用首尾固定的随机游走生成有趋势且各不相同的开场曲线。
            double[] path = new double[60];
            for (int i = 1; i < path.Length; i++)
                path[i] = path[i - 1] + Noise(0.32);
            for (int i = 0; i < path.Length; i++)
            {
                double pct = path[i] + (change - path[59]) * i / 59.0;
                Append(stock, close * (1 + pct / 100), 1.2 + Noise(0.73));
            }
            Stocks.Add(stock);
            State state = new State();
            states.Add(stock, state);
            for (int i = 0; i < Rules.Count; i++)
                state.Active[i] = Value(stock, i) >= Rules[i].Threshold;
        }

        private double Noise(double amplitude)
        {
            return amplitude * (2 * random.NextDouble() - 1);
        }

        private static void Append(Stock s, double price, double volumeRatio)
        {
            s.Price = Math.Max(0.01, Math.Round(price, 2, MidpointRounding.AwayFromZero));
            s.High = Math.Max(s.High, s.Price);
            s.Low = Math.Min(s.Low, s.Price);
            s.VolumeRatio = Math.Round(Math.Max(0.1, volumeRatio), 2);
            if (s.Points.Count == 120) s.Points.RemoveAt(0);
            s.Points.Add(s.Price);
            double reference = s.Points[Math.Max(0, s.Points.Count - 6)];
            s.Delta = Math.Round(100 * (s.Price / reference - 1), 2);
            s.Change = Math.Round(100 * (s.Price / s.PreviousClose - 1), 2);
        }

        public List<Signal> Tick(DateTime now, Predicate<Stock> inScope = null)
        {
            var result = new List<Signal>();
            Stock focus = null;
            if (--ticksToEvent == 0)
            {
                ticksToEvent = random.Next(10, 22);
                var watched = Stocks.FindAll(s => s.Watched);
                var pool = watched.Count > 0 && random.Next(5) != 0 ? watched : Stocks;
                focus = pool[random.Next(pool.Count)];
            }
            foreach (Stock s in Stocks)
            {
                double movement = Noise(0.15) - s.Change * 0.004;
                double volume = s.VolumeRatio * 0.70 + 0.35 + Noise(0.23);
                // 自然异动与配置阈值无关，调高阈值后可能不再命中。
                if (s == focus)
                {
                    if (random.Next(3) == 0)
                        volume = 3.25 + Noise(0.65);
                    else
                    {
                        bool rise = s.Change < -5 || (s.Change < 5 && random.Next(2) == 0);
                        movement = (rise ? 1 : -1) * (2.2 + Noise(0.32));
                    }
                }
                Append(s, s.Price * (1 + movement / 100), volume);
                Evaluate(s, now, -1, result, inScope == null || inScope(s));
            }
            return result;
        }

        // 单独演示选中的规则。避免快速拉升同时越过涨幅门槛时产生额外通知。
        public List<Signal> Trigger(Stock stock, int index, DateTime now)
        {
            if (stock == null || !states.ContainsKey(stock)) throw new ArgumentException("请选择模拟股票", "stock");
            if (index < 0 || index >= Rules.Count) throw new ArgumentOutOfRangeException("index");
            var result = new List<Signal>();
            if (!Rules[index].Enabled) return result;
            double price = stock.Price;
            double volume = stock.VolumeRatio;
            double target = Rules[index].Threshold + 0.2;
            double reference = stock.Points[stock.Points.Count - 5];
            switch (index)
            {
                case 0: price = Math.Max(price + 0.01, Math.Ceiling(reference * (100 + target)) / 100); break;
                case 1: price = Math.Min(price - 0.01, Math.Floor(reference * (100 - target)) / 100); break;
                case 2: volume = target; break;
                case 3: price = Math.Max(price + 0.01, Math.Ceiling(stock.PreviousClose * (100 + target)) / 100); break;
            }
            Append(stock, price, volume);
            Evaluate(stock, now, index, result);
            return result;
        }

        private static double Value(Stock stock, int i)
        {
            switch (i)
            {
                case 0: return stock.Delta;
                case 1: return -stock.Delta;
                case 2: return stock.VolumeRatio;
                default: return stock.Change;
            }
        }

        private void Evaluate(Stock s, DateTime now, int demo, List<Signal> result, bool monitored = true)
        {
            var state = states[s];
            for (int i = 0; i < Rules.Count; i++)
            {
                Rule rule = Rules[i];
                double value = Value(s, i);
                bool active = rule.Enabled && value >= rule.Threshold;
                bool crossed = active && !state.Active[i];
                state.Active[i] = active;
                if (demo >= 0)
                {
                    if (i != demo || !active) continue;
                }
                else
                {
                    // 所有股票都更新条件状态，只有监控范围内的触发才占用冷却时间。
                    if (!monitored || !crossed) continue;
                    DateTime? last = state.LastAlert[i];
                    if (last.HasValue && (now - last.Value).TotalSeconds < 60) continue;
                }
                state.LastAlert[i] = now;
                string label = i == 0 ? "近 5 次更新上涨" : i == 1 ? "近 5 次更新下跌" : i == 2 ? "量比达到" : "较昨收上涨";
                result.Add(new Signal
                {
                    Time = now, Stock = s, Kind = rule.Name, Price = s.Price, Change = s.Change,
                    Detail = string.Format("{0} {1:F2}{2}，阈值 {3:0.##}{2}", label, value, rule.Unit, rule.Threshold)
                });
            }
        }
    }
}
