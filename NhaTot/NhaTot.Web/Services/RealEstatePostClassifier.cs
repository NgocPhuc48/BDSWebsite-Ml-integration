using System.Text.RegularExpressions;

namespace NhaTot.Web.Services;

public enum PostIntentLabel
{
    Offer = 0,
    Demand = 1,
    Noise = 2
}

public sealed record PostClassificationResult(
    PostIntentLabel Label,
    double Confidence,
    double OfferProb,
    double DemandProb,
    double NoiseProb,
    string Reason);

public sealed record LabeledTextSample(string Text, PostIntentLabel Label);

/// <summary>
/// Pure-C# 3-class NLP classifier (TF-IDF unigrams + bigrams + domain structural features
/// with L2-regularized Multinomial Logistic Regression) for OFFER / DEMAND / NOISE triage.
/// </summary>
public sealed class RealEstateTextClassifierModel
{
    private const int ClassCount = 3;
    private const int StructuralFeatureCount = 7;

    private readonly Dictionary<string, int> _vocab;
    private readonly double[] _idf;
    private readonly double[][] _weights;
    private readonly double[] _biases;

    public int TotalSamples { get; }
    public int OfferSampleCount { get; }
    public int DemandSampleCount { get; }
    public int NoiseSampleCount { get; }
    public double TrainingAccuracy { get; }

    private static readonly Regex AreaRegex = new(
        @"\b\d+(?:[.,]\d+)?\s*(?:m2|m²|ha|hecta|sao)\b|\b\d+(?:[.,]\d+)?\s*x\s*\d+(?:[.,]\d+)?\b",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex PhoneRegex = new(
        @"(?<!\d)(?:\+?84|0)(?:3|5|7|8|9)(?:[\s.\-]?\d){8}(?!\d)",
        RegexOptions.Compiled);

    private static readonly Regex OfferPhraseRegex = new(
        @"\b(?:chinh chu ban|can ban|ban gap|ban nhanh|cho thue|chuyen nhuong|sang nhuong|gia ban|ban lo dat|ban chung cu|ban can ho|ban biet thu)\b|\bban\s+(?:dat|nha)\s+(?:nen|tho cu|mat tien|mat duong|chinh chu|gia|tai|o|kdt|du an|phuong|xa|tp|\d)",
        RegexOptions.Compiled);

    private static readonly Regex DemandPhraseRegex = new(
        @"\b(?:can mua dat|can mua nha|can mua du an|can mua so luong lon|dang can mua|tim mua dat|tim mua nha|can tim dat|can tim nha|can thue nha|can thue phong|can thue mat bang|tim thue|khach tim mua|khach can mua|khach em dang can mua|nhu cau mua|muon mua dat|muon mua nha|ai co dat|ai co nha|ai co hang|tim dat|tim nha)\b|\b(?:tai chinh|ngan sach)\s*(?:tam|khoang|tu|duoi|tren|mua|tim|\d)",
        RegexOptions.Compiled);

    private static readonly Regex TokenSplitRegex = new(@"[^a-z0-9]+", RegexOptions.Compiled);

    private RealEstateTextClassifierModel(
        Dictionary<string, int> vocab,
        double[] idf,
        double[][] weights,
        double[] biases,
        int totalSamples,
        int offerCount,
        int demandCount,
        int noiseCount,
        double trainingAccuracy)
    {
        _vocab = vocab;
        _idf = idf;
        _weights = weights;
        _biases = biases;
        TotalSamples = totalSamples;
        OfferSampleCount = offerCount;
        DemandSampleCount = demandCount;
        NoiseSampleCount = noiseCount;
        TrainingAccuracy = trainingAccuracy;
    }

    public static RealEstateTextClassifierModel TrainDefault() => Train(DefaultSeedSamples);

    public static RealEstateTextClassifierModel Train(IEnumerable<LabeledTextSample> extraSamples)
    {
        var samples = DefaultSeedSamples
            .Concat(extraSamples ?? [])
            .Where(s => !string.IsNullOrWhiteSpace(s.Text))
            .GroupBy(s => RealEstateTextExtractor.Normalize(s.Text))
            .Select(g => g.Last())
            .ToList();

        if (samples.Count < 12)
            samples = DefaultSeedSamples.ToList();

        var docTokens = samples.Select(s => ExtractTokens(s.Text)).ToList();
        var df = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var tokens in docTokens)
        {
            foreach (var tok in tokens.Distinct(StringComparer.Ordinal))
            {
                df[tok] = df.TryGetValue(tok, out var c) ? c + 1 : 1;
            }
        }

        const int maxVocab = 2500;
        var selectedTerms = df
            .OrderByDescending(kv => kv.Value)
            .ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Take(maxVocab)
            .Select(kv => kv.Key)
            .ToList();

        var vocab = new Dictionary<string, int>(selectedTerms.Count, StringComparer.Ordinal);
        var idf = new double[selectedTerms.Count];
        var nDocs = (double)samples.Count;
        for (var i = 0; i < selectedTerms.Count; i++)
        {
            var term = selectedTerms[i];
            vocab[term] = i;
            idf[i] = Math.Log((nDocs + 1.0) / (df[term] + 1.0)) + 1.0;
        }

        var dim = vocab.Count + StructuralFeatureCount;
        var features = new List<SparseFeatureVector>(samples.Count);
        var labels = new int[samples.Count];
        var classCounts = new int[ClassCount];

        for (var i = 0; i < samples.Count; i++)
        {
            features.Add(Featurize(samples[i].Text, docTokens[i], vocab, idf));
            var lbl = (int)samples[i].Label;
            labels[i] = lbl;
            classCounts[lbl]++;
        }

        // Balance class weights so minority classes are learned equally well.
        var classWeights = new double[ClassCount];
        for (var c = 0; c < ClassCount; c++)
        {
            classWeights[c] = classCounts[c] > 0
                ? samples.Count / (ClassCount * (double)classCounts[c])
                : 1.0;
        }

        var weights = new double[ClassCount][];
        for (var c = 0; c < ClassCount; c++)
            weights[c] = new double[dim];
        var biases = new double[ClassCount];

        const int epochs = 220;
        const double lr = 0.65;
        const double l2 = 0.0018;

        var gradW = new double[ClassCount][];
        for (var c = 0; c < ClassCount; c++)
            gradW[c] = new double[dim];
        var gradB = new double[ClassCount];

        for (var epoch = 0; epoch < epochs; epoch++)
        {
            for (var c = 0; c < ClassCount; c++)
            {
                Array.Clear(gradW[c], 0, dim);
                gradB[c] = 0;
            }

            var totalWeight = 0.0;
            for (var i = 0; i < features.Count; i++)
            {
                var vec = features[i];
                var target = labels[i];
                var sw = classWeights[target];
                totalWeight += sw;

                var probs = PredictProbs(vec, weights, biases);
                for (var c = 0; c < ClassCount; c++)
                {
                    var err = (probs[c] - (c == target ? 1.0 : 0.0)) * sw;
                    gradB[c] += err;
                    foreach (var (idx, val) in vec.Entries)
                    {
                        gradW[c][idx] += err * val;
                    }
                }
            }

            var invN = totalWeight > 0 ? 1.0 / totalWeight : 1.0 / features.Count;
            var stepLr = lr / (1.0 + 0.005 * epoch);
            for (var c = 0; c < ClassCount; c++)
            {
                biases[c] -= stepLr * gradB[c] * invN;
                var wc = weights[c];
                var gc = gradW[c];
                for (var j = 0; j < dim; j++)
                {
                    wc[j] -= stepLr * (gc[j] * invN + l2 * wc[j]);
                }
            }
        }

        var correct = 0;
        for (var i = 0; i < features.Count; i++)
        {
            var probs = PredictProbs(features[i], weights, biases);
            if (ArgMax(probs) == labels[i]) correct++;
        }

        return new RealEstateTextClassifierModel(
            vocab,
            idf,
            weights,
            biases,
            samples.Count,
            classCounts[0],
            classCounts[1],
            classCounts[2],
            samples.Count > 0 ? (double)correct / samples.Count : 1.0);
    }

    public PostClassificationResult Predict(string? title, string? content)
    {
        var combined = string.Join(" ", new[] { title, content }.Where(x => !string.IsNullOrWhiteSpace(x))).Trim();
        if (string.IsNullOrWhiteSpace(combined))
            return new PostClassificationResult(PostIntentLabel.Noise, 1.0, 0, 0, 1.0, "Nội dung trống");

        var tokens = ExtractTokens(combined);
        var vec = Featurize(combined, tokens, _vocab, _idf);
        var probs = PredictProbs(vec, _weights, _biases);
        var best = ArgMax(probs);
        var label = (PostIntentLabel)best;
        var confidence = probs[best];

        var reason = label switch
        {
            PostIntentLabel.Offer => "Chứa tín hiệu chào bán / cho thuê BĐS",
            PostIntentLabel.Demand => "Chứa tín hiệu nhu cầu tìm mua / tìm thuê BĐS",
            _ => "Tin kể chuyện, tin tức, spam hoặc rao vặt ngoài BĐS"
        };

        return new PostClassificationResult(label, confidence, probs[0], probs[1], probs[2], reason);
    }

    private sealed record SparseFeatureVector((int Index, double Value)[] Entries);

    private static SparseFeatureVector Featurize(
        string rawText,
        List<string> tokens,
        Dictionary<string, int> vocab,
        double[] idf)
    {
        var tf = new Dictionary<int, double>();
        foreach (var tok in tokens)
        {
            if (vocab.TryGetValue(tok, out var idx))
            {
                tf[idx] = tf.TryGetValue(idx, out var c) ? c + 1.0 : 1.0;
            }
        }

        var list = new List<(int Index, double Value)>(tf.Count + StructuralFeatureCount);
        double normSq = 0;
        foreach (var (idx, count) in tf)
        {
            var val = (1.0 + Math.Log(count)) * idf[idx];
            normSq += val * val;
            list.Add((idx, val));
        }

        if (normSq > 0)
        {
            var invNorm = 1.0 / Math.Sqrt(normSq);
            for (var i = 0; i < list.Count; i++)
            {
                list[i] = (list[i].Index, list[i].Value * invNorm);
            }
        }

        var norm = RealEstateTextExtractor.Normalize(rawText);
        var rawNormAccented = rawText.Trim().ToLowerInvariant();

        var hasArea = AreaRegex.IsMatch(rawText);
        var hasDetail = ContainsAny(norm,
            "so do", "so hong", "tho cu", "mat tien", "duong rong", "phong ngu",
            "chung cu", "lo dat", "dat nen", "nha pho", "nha cap 4", "can ho",
            "huong dong", "huong tay", "huong nam", "huong bac", "du an", "kdt", "chdv");
        var hasPhone = PhoneRegex.IsMatch(rawText);
        var hasDemand = DemandPhraseRegex.IsMatch(norm);
        var hasOffer = !hasDemand && (OfferPhraseRegex.IsMatch(norm) || rawNormAccented.Contains("bán đất", StringComparison.Ordinal) || rawNormAccented.Contains("bán nhà", StringComparison.Ordinal));
        var hasNoiseNarrative = ContainsAny(norm,
            "bo truong", "bi thu", "chinh quyen", "chinh khach", "share lan toa",
            "nhan nut share", "tuyen dung", "tap vu", "lao dong pho thong",
            "li xi", "tau hoa", "capcut", "tiktok awards", "bat coc", "khung bo",
            "gaming phone", "ao thun", "cho lap xuong", "vay tin chap", "vay nong",
            "sim so dep", "nop vao ngan sach", "di mua pin", "di cho nau an", "chu quan",
            "quoc lo 39b", "cua tra ly", "tu thuong cang");
        var isLongNonSpec = rawText.Length > 420 && !hasArea && !hasPhone && !hasDetail;

        var offset = vocab.Count;
        const double structWeight = 1.25;
        if (hasArea) list.Add((offset + 0, structWeight));
        if (hasDetail) list.Add((offset + 1, structWeight));
        if (hasPhone) list.Add((offset + 2, structWeight));
        if (hasOffer) list.Add((offset + 3, structWeight));
        if (hasDemand) list.Add((offset + 4, structWeight));
        if (hasNoiseNarrative) list.Add((offset + 5, structWeight * 1.4));
        if (isLongNonSpec) list.Add((offset + 6, structWeight));

        return new SparseFeatureVector(list.ToArray());
    }

    private static double[] PredictProbs(SparseFeatureVector vec, double[][] weights, double[] biases)
    {
        var logits = new double[ClassCount];
        var maxLogit = double.NegativeInfinity;
        for (var c = 0; c < ClassCount; c++)
        {
            var sum = biases[c];
            var wc = weights[c];
            foreach (var (idx, val) in vec.Entries)
            {
                sum += wc[idx] * val;
            }
            logits[c] = sum;
            if (sum > maxLogit) maxLogit = sum;
        }

        var exps = new double[ClassCount];
        var denom = 0.0;
        for (var c = 0; c < ClassCount; c++)
        {
            exps[c] = Math.Exp(logits[c] - maxLogit);
            denom += exps[c];
        }

        for (var c = 0; c < ClassCount; c++)
            exps[c] /= denom;
        return exps;
    }

    private static int ArgMax(double[] probs)
    {
        var best = 0;
        for (var i = 1; i < probs.Length; i++)
        {
            if (probs[i] > probs[best]) best = i;
        }
        return best;
    }

    private static List<string> ExtractTokens(string text)
    {
        var norm = RealEstateTextExtractor.Normalize(text);
        if (string.IsNullOrWhiteSpace(norm))
            return [];

        var rawParts = TokenSplitRegex.Split(norm)
            .Where(t => t.Length >= 2 || t is "m" or "s")
            .Take(220)
            .ToList();

        var result = new List<string>(rawParts.Count * 2);
        for (var i = 0; i < rawParts.Count; i++)
        {
            var tok = NormalizeNumericToken(rawParts[i]);
            result.Add(tok);
            if (i + 1 < rawParts.Count)
            {
                var next = NormalizeNumericToken(rawParts[i + 1]);
                result.Add($"{tok}_{next}");
            }
        }
        return result;
    }

    private static string NormalizeNumericToken(string tok)
    {
        if (tok.All(char.IsDigit))
            return tok.Length >= 9 ? "__phone__" : "__num__";
        return tok;
    }

    private static bool ContainsAny(string haystack, params string[] needles) =>
        needles.Any(n => haystack.Contains(n, StringComparison.Ordinal));

    public static IReadOnlyList<LabeledTextSample> DefaultSeedSamples { get; } =
    [
        // --- OFFER (Bán / Cho thuê BĐS Nghệ An & Hà Tĩnh) ---
        new("Bán đất nền 120m2 phường Hưng Bình TP Vinh Nghệ An giá 2,4 tỷ sổ đỏ chính chủ LH 0912345678", PostIntentLabel.Offer),
        new("Chính chủ bán nhanh lô đất thổ cư 150m2 xóm 5 Nghi Phú TP Vinh đường rộng 9m giá 1,85 tỷ", PostIntentLabel.Offer),
        new("Cần bán nhà 3 tầng mặt đường Trường Thi TP Vinh diện tích 95m2 giá bán 4,2 tỷ sổ hồng trao tay", PostIntentLabel.Offer),
        new("Bán gấp căn hộ chung cư Tecco Quang Trung 68m2 2 phòng ngủ full nội thất giá 1,55 tỷ", PostIntentLabel.Offer),
        new("Sang nhượng lô đất dự án VSIP Hưng Nguyên Nghệ An 162m2 mặt tiền 8m giá 36 triệu/m2", PostIntentLabel.Offer),
        new("Bán đất ven biển Cửa Lò Nghệ An 200m2 hướng Đông Nam đường nhựa 15m giá 3,1 tỷ LH 0987654321", PostIntentLabel.Offer),
        new("Chính chủ bán nhà cấp 4 phường Bến Thủy TP Vinh 110m2 đường ô tô tránh giá 2,1 tỷ", PostIntentLabel.Offer),
        new("Bán đất Hà Tĩnh trung tâm phường Bắc Hà diện tích 140m2 mặt tiền 7m giá 2,6 tỷ sổ đỏ riêng", PostIntentLabel.Offer),
        new("Bán lô đất đẹp Thạch Hà Hà Tĩnh 180m2 thổ cư 100% giá 950 triệu liên hệ chính chủ 0971234567", PostIntentLabel.Offer),
        new("Chuyển nhượng căn shophouse khu đô thị Vinh Heritage Lê Mao 140m2 giá 6,5 tỷ", PostIntentLabel.Offer),
        new("Bán nhà 2 tầng khối Yên Toàn phường Hà Huy Tập Vinh 85m2 3PN giá 2,95 tỷ", PostIntentLabel.Offer),
        new("Cho thuê căn hộ chung cư Bảo Sơn Lê Lợi 65m2 2PN đủ nội thất giá 7,5 triệu/tháng", PostIntentLabel.Offer),
        new("Cho thuê nhà nguyên căn 3 tầng đường Nguyễn Văn Cừ TP Vinh làm văn phòng giá 15 triệu/tháng", PostIntentLabel.Offer),
        new("Cho thuê phòng trọ khép kín gần Đại học Vinh phường Bến Thủy 25m2 giá 2 triệu", PostIntentLabel.Offer),
        new("Bán đất mặt đường Ngô Tuân Hưng Bình TP Vinh 130m2 kinh doanh sầm uất giá 4,8 tỷ", PostIntentLabel.Offer),
        new("Hạ giá bán gấp lô đất Quán Bàu TP Vinh 105m2 hướng Tây Tứ Trạch giá 2,2 tỷ", PostIntentLabel.Offer),
        new("Bán đất Nghi Lộc Nghệ An cách Quốc lộ 1A 200m 220m2 giá 1,35 tỷ sổ hồng chính chủ", PostIntentLabel.Offer),
        new("Bán biệt thự 3 tầng KĐT mới Vinh Tân 250m2 hoàn thiện đẹp giá 9,2 tỷ", PostIntentLabel.Offer),
        new("Bán đất Kỳ Anh Hà Tĩnh gần Vũng Áng 160m2 đường 12m giá 1,1 tỷ", PostIntentLabel.Offer),
        new("Bán nhà mới xây 2,5 tầng xã Nghi Kim TP Vinh 100m2 đường 7m giá 2,35 tỷ", PostIntentLabel.Offer),
        new("Bán chung cư Handico 30 Quang Trung 72m2 2PN 2WC ban công thoáng giá 1,68 tỷ", PostIntentLabel.Offer),
        new("Cho thuê mặt bằng kinh doanh đường Lê Hồng Phong TP Vinh 90m2 giá 18 triệu", PostIntentLabel.Offer),
        new("Bán lô góc 2 mặt tiền Hưng Dũng TP Vinh 135m2 sổ đỏ chính chủ giá 3,4 tỷ", PostIntentLabel.Offer),
        new("Bán đất Diễn Châu Nghệ An khu đấu giá Diễn Kỷ 160m2 giá 1,75 tỷ LH 0965432198", PostIntentLabel.Offer),

        // --- DEMAND (Cần mua / Cần thuê BĐS Nghệ An & Hà Tĩnh) ---
        new("Cần mua đất TP Vinh Nghệ An tài chính tầm 1,8 đến 2,2 tỷ diện tích trên 100m2 ai có inbox", PostIntentLabel.Demand),
        new("Tìm mua nhà ở phường Trường Thi hoặc Hưng Bình TP Vinh ngân sách dưới 3,5 tỷ sổ đỏ rõ ràng", PostIntentLabel.Demand),
        new("Cần tìm lô đất Hưng Lộc hoặc Nghi Phú đường ô tô vào được tài chính khoảng 1,5 tỷ", PostIntentLabel.Demand),
        new("Khách cần mua gấp chung cư khu vực Quang Trung Lê Lợi TP Vinh 2 phòng ngủ tài chính 1,6 tỷ", PostIntentLabel.Demand),
        new("Mình cần mua đất nền Cửa Lò Nghệ An hướng Đông Nam diện tích từ 150m2 trở lên giá tầm 2,5 tỷ", PostIntentLabel.Demand),
        new("Tìm mua đất ở Hà Tĩnh khu vực thành phố Hà Tĩnh tài chính quanh 1,2 tỷ anh chị có hàng gửi giúp", PostIntentLabel.Demand),
        new("Cần mua nhà 2 tầng có sân đậu ô tô ở Bến Thủy hoặc Trung Đô Vinh ngân sách tối đa 3 tỷ", PostIntentLabel.Demand),
        new("Ai có đất khu vực Quán Bàu Vinh diện tích 90-120m2 tầm giá 2 tỷ bán báo em với ạ", PostIntentLabel.Demand),
        new("Nhu cầu mua đất đầu tư tại Hưng Nguyên hoặc Nghi Lộc tài chính dưới 1 tỷ đường rộng 5m", PostIntentLabel.Demand),
        new("Cần thuê chung cư 2 phòng ngủ full nội thất trung tâm TP Vinh giá tầm 6-8 triệu/tháng", PostIntentLabel.Demand),
        new("Tìm thuê mặt bằng kinh doanh đường Nguyễn Văn Cừ hoặc Hà Huy Tập Vinh diện tích khoảng 70m2", PostIntentLabel.Demand),
        new("Gia đình cần thuê nhà nguyên căn phường Lê Mao hoặc Hưng Phúc Vinh ngân sách 8 triệu", PostIntentLabel.Demand),
        new("Cần mua đất thổ cư Diễn Châu Nghệ An diện tích 120-200m2 tài chính 1,4 tỷ chính chủ càng tốt", PostIntentLabel.Demand),
        new("Tìm mua gấp lô đất Hà Huy Tập Vinh mặt tiền tối thiểu 5m ngân sách khoảng 2,8 tỷ", PostIntentLabel.Demand),
        new("Khách tìm mua biệt thự khu đô thị Vinh Heritage hoặc Eco Central Park tài chính 7 đến 9 tỷ", PostIntentLabel.Demand),
        new("Muốn mua 1 lô đất ở xã Nghi Ân hoặc Nghi Đức Vinh tầm 1,1 tỷ để ở lâu dài", PostIntentLabel.Demand),
        new("Cần tìm phòng trọ khép kín có điều hòa nóng lạnh gần ĐH Vinh giá 2 triệu", PostIntentLabel.Demand),
        new("Tìm mua đất Kỳ Anh hoặc Cẩm Xuyên Hà Tĩnh có sổ đỏ sẵn tài chính 800 triệu", PostIntentLabel.Demand),
        new("Cần mua chung cư T&T Victoria hoặc Bảo Sơn TP Vinh diện tích trên 65m2 tầm 2 tỷ", PostIntentLabel.Demand),
        new("Mình tìm mua đất tái định cư Vinh Tân hoặc Đông Vĩnh ngân sách khoảng 2,4 tỷ LH 0941234567", PostIntentLabel.Demand),
        new("E cần mua đất có nhà tạm khu vực Cửa Lò Nghệ An ai có ib e nhé Zalo 0911172686", PostIntentLabel.Demand),
        new("Khách em đang cần mua đất rừng tại Nghệ An anh chị em bạn bè ai có đất rừng cần bán thì ib riêng Zalo 0962650377", PostIntentLabel.Demand),
        new("Tài chính 1 tỷ khách cần mua đất rừng vùng Tân Kỳ Nghệ An 0961185678 anh em kết nối giúp em với ạ", PostIntentLabel.Demand),
        new("Khách cần mua dự án tối thiểu 1 hecta dọc đường QL46 ra KCN Nam Cấm hoặc Cửa Lò kho xưởng đất tmdv đều được LH 0559356358", PostIntentLabel.Demand),
        new("Cần mua số lượng lớn BĐS Diễn Châu Nghệ An khách nào cần bán gửi thông tin lô đất giúp em Zalo 0968177789", PostIntentLabel.Demand),

        // --- NOISE (Báo chí, kể chuyện, chính trị, tuyển dụng, rao vặt ngoài BĐS, spam) ---
        new("Nguyên Bộ trưởng đi mua pin. Bác là vị lãnh đạo liêm khiết chí công vô tư khi làm bí thư tỉnh Nghệ An tự đạp xe ra chợ Vinh nấu ăn, từ chối mảnh đất và xe con, tiền lì xì 1,2 tỷ mang nộp vào ngân sách, mặc cả có bán đắt không đấy, nhấn nút Share lan tỏa", PostIntentLabel.Noise),
        new("Vị chính khách nổi tiếng từ chối cấp đất cấp xe ở Nghệ An, đem tiền nộp ngân sách hàng tỷ đồng khiến bà con chợ Vinh xúc động, hãy share bài viết để lan tỏa điều tử tế", PostIntentLabel.Noise),
        new("Thị trấn Tiền Hải thành lập ngày 13/12/1986 trên diện tích tự nhiên 89,95 ha nhân khẩu xã Tây Sơn quốc lộ 39B cách cửa Trà Lý 6km", PostIntentLabel.Noise),
        new("Có ai nhận ra điều đặc biệt trong thiết kế sân khấu Hưng Yên tinh hoa đất Việt không", PostIntentLabel.Noise),
        new("Từ thương cảng sầm uất một thời đến đô thị hơn 10.000 cư dân Phố Hiến Heritage Collection đang viết tiếp câu chuyện giao thương tại Hưng Yên", PostIntentLabel.Noise),
        new("Bắt cóc người phá nhà dân chính quyền mới là kẻ khủng bố bài viết bức xúc trên mạng xã hội", PostIntentLabel.Noise),
        new("Tuyển tạp vụ nhà hàng tại Gò Vấp thu nhập 9-10 triệu không cần kinh nghiệm lao động phổ thông Long An", PostIntentLabel.Noise),
        new("Tuyển dụng nữ thu ngân làm việc tại TP Hồ Chí Minh lương 10 triệu bao ăn ở", PostIntentLabel.Noise),
        new("Bán điện thoại Rog Phone 7 gaming phone ram 16GB giá 7 triệu 8 tại Bình Dương", PostIntentLabel.Noise),
        new("Laptop Dell Precision 5550 i7 10850H ram 16GB ssd 512GB máy lướt Mỹ giá 13,2 triệu Hà Nội", PostIntentLabel.Noise),
        new("Thinkpad T470 i7 7500u ram 8g ssd 256G máy đẹp nguyên zin giá 4 triệu TP HCM", PostIntentLabel.Noise),
        new("Bán xe ô tô Ford Everest Titanium 7 chỗ máy dầu tự động màu xám giá 1,04 tỷ TP Hồ Chí Minh", PostIntentLabel.Noise),
        new("Bán xe máy Yamaha Janus màu đỏ biển Cần Thơ giá 12 triệu chính chủ", PostIntentLabel.Noise),
        new("Máy ảnh DSLR Canon 700D kèm ống kính 18-55mm đen giá 6,9 triệu", PostIntentLabel.Noise),
        new("Chó lạp xưởng đen tuyền thuần chủng tiêm phòng đủ giá 3 triệu tại TP HCM", PostIntentLabel.Noise),
        new("Áo thun nam Chrome Hearts cotton cao cấp giá 750k ship toàn quốc", PostIntentLabel.Noise),
        new("Cáp điều khiển 20x0.5mm2 Altek Kabel chính hãng giá 12000đ/m", PostIntentLabel.Noise),
        new("Sự kiện vinh danh TikTok Awards Việt Nam 2023 rực rỡ sắc màu cùng các nhà sáng tạo nội dung", PostIntentLabel.Noise),
        new("CapCut is a new easy to use video editing tool designed for mobile platforms with free templates and filters", PostIntentLabel.Noise),
        new("Chẳng mê lắm đâu nhưng đi ngang thấy đẹp quá mọi người ạ Nghệ An quê tôi", PostIntentLabel.Noise),
        new("Hỗ trợ vay tín chấp vay nóng giải ngân trong ngày chỉ cần CCCD lãi suất thấp không thế chấp", PostIntentLabel.Noise),
        new("Thanh lý sim số đẹp tứ quý 8888 giá rẻ giao dịch toàn quốc", PostIntentLabel.Noise),
        new("Cầm đồ uy tín giải ngân nhanh lãi suất ưu đãi nhận cầm ô tô xe máy điện thoại", PostIntentLabel.Noise),
        new("Kỷ niệm ngày giải phóng miền Nam 30/4 quê hương Nghệ An đổi mới từng ngày kinh tế tăng trưởng", PostIntentLabel.Noise),
        new("Review quán bún bò Huế ngon bổ rẻ gần chợ Vinh Nghệ An ăn một lần nhớ mãi không đắt chút nào", PostIntentLabel.Noise),
        new("Cảnh báo lừa đảo giả danh công an gọi điện lừa chuyển tiền ngân hàng hàng tỷ đồng tại Nghệ An", PostIntentLabel.Noise),
        new("Tuyển nhân viên kinh doanh bất động sản tại TP Vinh lương cứng 8 triệu hoa hồng cao không áp doanh số", PostIntentLabel.Noise),
        new("Đội tuyển bóng đá Sông Lam Nghệ An giành chiến thắng kịch tính trên sân Vinh chiều cuối tuần", PostIntentLabel.Noise)
    ];
}
