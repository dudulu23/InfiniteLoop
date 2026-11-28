using MongoDB.Bson;

namespace AscNet.Common.Storage.Local
{
    /// <summary>
    /// Evaluates the rendered BSON form of a Mongo filter document against a stored document.
    /// </summary>
    /// <remarks>
    /// Only the operators AscNet's filters actually render to are supported; anything else throws instead of
    /// silently matching nothing (a wrong "no match" would look like lost progress to the player).
    /// </remarks>
    internal static class BsonQuery
    {
        public static bool Matches(BsonDocument document, BsonDocument filter)
        {
            foreach (BsonElement element in filter)
            {
                if (element.Name.StartsWith('$'))
                {
                    if (!MatchesDocumentOperator(document, element))
                        return false;
                    continue;
                }

                if (!MatchesField(document, element.Name, element.Value))
                    return false;
            }

            return true;
        }

        private static bool MatchesDocumentOperator(BsonDocument document, BsonElement element)
        {
            switch (element.Name)
            {
                case "$and":
                    return element.Value.AsBsonArray.All(condition => Matches(document, condition.AsBsonDocument));
                case "$or":
                    return element.Value.AsBsonArray.Any(condition => Matches(document, condition.AsBsonDocument));
                case "$nor":
                    return !element.Value.AsBsonArray.Any(condition => Matches(document, condition.AsBsonDocument));
                case "$expr":
                    return Truthy(EvaluateExpressionValue(document, element.Value));
                case "$comment":
                    return true;
                default:
                    throw new NotSupportedException($"Local store does not implement filter operator '{element.Name}'.");
            }
        }

        private static bool MatchesField(BsonDocument document, string path, BsonValue condition)
        {
            List<BsonValue> candidates = Resolve(document, path);

            if (condition.IsBsonDocument && IsOperatorDocument(condition.AsBsonDocument))
            {
                foreach (BsonElement operation in condition.AsBsonDocument)
                {
                    if (!MatchesOperator(candidates, operation.Name, operation.Value))
                        return false;
                }

                return true;
            }

            return candidates.Any(candidate => AnyEquals(candidate, condition));
        }

        private static bool IsOperatorDocument(BsonDocument document)
        {
            foreach (BsonElement element in document)
                return element.Name.StartsWith('$');

            return false;
        }

        private static bool MatchesOperator(List<BsonValue> candidates, string name, BsonValue operand)
        {
            bool exists = candidates.Count > 0;

            switch (name)
            {
                case "$eq":
                    return candidates.Any(candidate => AnyEquals(candidate, operand));
                case "$ne":
                    return !candidates.Any(candidate => AnyEquals(candidate, operand));
                case "$gt":
                    return candidates.Any(candidate => CompareAny(candidate, operand, value => value > 0));
                case "$gte":
                    return candidates.Any(candidate => CompareAny(candidate, operand, value => value >= 0));
                case "$lt":
                    return candidates.Any(candidate => CompareAny(candidate, operand, value => value < 0));
                case "$lte":
                    return candidates.Any(candidate => CompareAny(candidate, operand, value => value <= 0));
                case "$in":
                    return candidates.Any(candidate => operand.AsBsonArray.Any(item => AnyEquals(candidate, item)));
                case "$nin":
                    return !candidates.Any(candidate => operand.AsBsonArray.Any(item => AnyEquals(candidate, item)));
                case "$exists":
                    return operand.ToBoolean() == exists;
                case "$size":
                    return candidates.Any(candidate => candidate.IsBsonArray && candidate.AsBsonArray.Count == operand.ToInt32());
                case "$all":
                    return candidates.Any(candidate => candidate.IsBsonArray &&
                        operand.AsBsonArray.All(item => candidate.AsBsonArray.Any(element => AnyEquals(element, item))));
                case "$elemMatch":
                    return candidates.Any(candidate => candidate.IsBsonArray &&
                        candidate.AsBsonArray.Any(element => element.IsBsonDocument &&
                            Matches(element.AsBsonDocument, operand.AsBsonDocument)));
                case "$not":
                    return !MatchesOperator(candidates, operand.AsBsonDocument.GetElement(0).Name, operand.AsBsonDocument.GetElement(0).Value);
                case "$regex":
                    return candidates.Any(candidate => candidate.IsString &&
                        System.Text.RegularExpressions.Regex.IsMatch(candidate.AsString, operand.IsBsonRegularExpression ? operand.AsBsonRegularExpression.Pattern : operand.AsString));
                case "$type":
                    return candidates.Any(candidate => MatchesType(candidate, operand));
                case "$options":
                    // Only valid next to $regex; the regex itself is evaluated above.
                    return true;
                case "$comment":
                    return true;
                default:
                    throw new NotSupportedException($"Local store does not implement filter operator '{name}'.");
            }
        }

        private static bool MatchesType(BsonValue candidate, BsonValue operand)
        {
            string name = operand.IsString ? operand.AsString : operand.ToInt32() switch
            {
                1 => "double", 2 => "string", 3 => "object", 4 => "array", 8 => "bool",
                9 => "date", 10 => "null", 16 => "int", 18 => "long", 19 => "decimal", _ => string.Empty
            };

            return name switch
            {
                "double" => candidate.IsDouble,
                "string" => candidate.IsString,
                "object" => candidate.IsBsonDocument,
                "array" => candidate.IsBsonArray,
                "bool" => candidate.IsBoolean,
                "date" => candidate.IsBsonDateTime,
                "null" => candidate.IsBsonNull,
                "int" => candidate.IsInt32,
                "long" => candidate.IsInt64,
                "decimal" => candidate.IsDecimal128,
                "number" => candidate.IsNumeric,
                _ => throw new NotSupportedException($"Local store does not implement $type '{name}'.")
            };
        }

        /// <summary>Equality with Mongo's multikey semantics: an array field matches an element or the whole array.</summary>
        public static bool AnyEquals(BsonValue candidate, BsonValue target)
        {
            if (IsNumber(candidate) && IsNumber(target))
                return ToDecimal(candidate) == ToDecimal(target);

            if (candidate.IsBsonArray)
            {
                if (candidate == target)
                    return true;

                return candidate.AsBsonArray.Any(element => AnyEquals(element, target));
            }

            // { field: null } also matches a missing field.
            if (target.IsBsonNull)
                return candidate.IsBsonNull;

            return candidate == target;
        }

        private static bool CompareAny(BsonValue candidate, BsonValue operand, Func<int, bool> accept)
        {
            if (candidate.IsBsonArray)
                return candidate.AsBsonArray.Any(element => accept(CompareValues(element, operand)));

            return accept(CompareValues(candidate, operand));
        }

        public static int CompareValues(BsonValue left, BsonValue right)
        {
            if (IsNumber(left) && IsNumber(right))
                return ToDecimal(left).CompareTo(ToDecimal(right));

            if (left.IsBsonNull || right.IsBsonNull)
                return (left.IsBsonNull ? 1 : 0) - (right.IsBsonNull ? 1 : 0);

            if (left.IsString && right.IsString)
                return string.CompareOrdinal(left.AsString, right.AsString);

            if (left.IsBsonDateTime && right.IsBsonDateTime)
                return left.AsBsonDateTime.ToUniversalTime().CompareTo(right.AsBsonDateTime.ToUniversalTime());

            return left.CompareTo(right);
        }

        private static bool IsNumber(BsonValue value) =>
            value.IsInt32 || value.IsInt64 || value.IsDouble || value.IsDecimal128;

        private static decimal ToDecimal(BsonValue value) => value.BsonType switch
        {
            BsonType.Int32 => value.AsInt32,
            BsonType.Int64 => value.AsInt64,
            BsonType.Double => (decimal)value.AsDouble,
            BsonType.Decimal128 => (decimal)value.AsDecimal128,
            _ => throw new NotSupportedException($"Not a number: {value.BsonType}.")
        };

        /// <summary>Collects the values a dotted path can address, descending into embedded and array documents (multikey).</summary>
        public static List<BsonValue> Resolve(BsonValue root, string path)
        {
            string[] segments = path.Split('.');
            List<BsonValue> results = [];
            Walk(root, segments, 0, results);
            return results;
        }

        private static void Walk(BsonValue value, string[] segments, int index, List<BsonValue> results)
        {
            if (index == segments.Length)
            {
                results.Add(value);
                return;
            }

            if (value.IsBsonDocument)
            {
                if (value.AsBsonDocument.TryGetValue(segments[index], out BsonValue next))
                    Walk(next, segments, index + 1, results);
                return;
            }

            if (!value.IsBsonArray)
                return;

            BsonArray array = value.AsBsonArray;

            // Numeric segment addresses an element; array-of-documents also supports the field on each element.
            if (int.TryParse(segments[index], out int position) && position >= 0 && position < array.Count)
                Walk(array[position], segments, index + 1, results);

            foreach (BsonValue element in array)
            {
                if (element.IsBsonDocument || element.IsBsonArray)
                    Walk(element, segments, index, results);
            }
        }

        public static BsonValue EvaluateExpressionValue(BsonDocument document, BsonValue expression)
        {
            if (expression.IsString)
            {
                string text = expression.AsString;
                if (text.StartsWith('$'))
                {
                    List<BsonValue> values = Resolve(document, text[1..]);
                    return values.Count > 0 ? values[0] : BsonNull.Value;
                }

                return expression;
            }

            if (!expression.IsBsonDocument)
                return expression;

            BsonDocument operation = expression.AsBsonDocument;
            if (operation.ElementCount != 1 || !operation.GetElement(0).Name.StartsWith('$'))
                throw new NotSupportedException("Local store only implements single-operator $expr expressions.");

            BsonElement element = operation.GetElement(0);

            switch (element.Name)
            {
                case "$size":
                {
                    BsonValue target = EvaluateExpressionValue(document, element.Value);
                    return target.IsBsonArray ? target.AsBsonArray.Count : 0;
                }
                case "$add":
                {
                    decimal sum = 0;
                    foreach (BsonValue item in element.Value.AsBsonArray)
                        sum += ToDecimal(EvaluateExpressionValue(document, item));
                    return (double)sum;
                }
                case "$subtract":
                {
                    BsonArray items = element.Value.AsBsonArray;
                    return (double)(ToDecimal(EvaluateExpressionValue(document, items[0])) - ToDecimal(EvaluateExpressionValue(document, items[1])));
                }
                case "$multiply":
                {
                    decimal product = 1;
                    foreach (BsonValue item in element.Value.AsBsonArray)
                        product *= ToDecimal(EvaluateExpressionValue(document, item));
                    return (double)product;
                }
                case "$eq":
                case "$ne":
                case "$gt":
                case "$gte":
                case "$lt":
                case "$lte":
                {
                    BsonArray items = element.Value.AsBsonArray;
                    int comparison = CompareValues(EvaluateExpressionValue(document, items[0]), EvaluateExpressionValue(document, items[1]));
                    return element.Name switch
                    {
                        "$eq" => comparison == 0,
                        "$ne" => comparison != 0,
                        "$gt" => comparison > 0,
                        "$gte" => comparison >= 0,
                        "$lt" => comparison < 0,
                        _ => comparison <= 0
                    };
                }
                case "$and":
                    return element.Value.AsBsonArray.All(item => Truthy(EvaluateExpressionValue(document, item)));
                case "$or":
                    return element.Value.AsBsonArray.Any(item => Truthy(EvaluateExpressionValue(document, item)));
                case "$not":
                    return !Truthy(EvaluateExpressionValue(document, element.Value));
                case "$cond":
                {
                    BsonArray items = element.Value.AsBsonArray;
                    return Truthy(EvaluateExpressionValue(document, items[0]))
                        ? EvaluateExpressionValue(document, items[1])
                        : EvaluateExpressionValue(document, items[2]);
                }
                default:
                    throw new NotSupportedException($"Local store does not implement $expr operator '{element.Name}'.");
            }
        }

        private static bool Truthy(BsonValue value) => value.BsonType switch
        {
            BsonType.Boolean => value.AsBoolean,
            BsonType.Int32 => value.AsInt32 != 0,
            BsonType.Int64 => value.AsInt64 != 0,
            BsonType.Double => value.AsDouble != 0,
            BsonType.Null => false,
            BsonType.String => value.AsString.Length > 0,
            _ => true
        };
    }
}
