using MongoDB.Bson;

namespace AscNet.Common.Storage.Local
{
    /// <summary>
    /// Applies the rendered BSON form of a Mongo update to a stored document, in place.
    /// </summary>
    /// <remarks>
    /// Supports the operator set AscNet renders (set/unset/inc/mul/min/max/setOnInsert/push/addToSet/pull/pullAll/pop/
    /// currentDate/rename) and the aggregation-style pipeline updates (<c>Update.Pipeline</c>). Anything else throws.
    /// </remarks>
    internal static class BsonUpdate
    {
        public static BsonDocument Apply(BsonDocument document, BsonValue update, bool isInsert)
        {
            if (update.IsBsonArray)
            {
                BsonDocument pipelined = document.DeepClone().AsBsonDocument;
                foreach (BsonValue stage in update.AsBsonArray)
                    ApplyStage(pipelined, stage.AsBsonDocument);
                return pipelined;
            }

            BsonDocument replacement = document.DeepClone().AsBsonDocument;
            foreach (BsonElement operation in update.AsBsonDocument)
                ApplyOperator(replacement, operation.Name, operation.Value, isInsert);

            return replacement;
        }

        private static void ApplyOperator(BsonDocument document, string name, BsonValue operand, bool isInsert)
        {
            switch (name)
            {
                case "$set":
                case "$setOnInsert":
                    if (name == "$setOnInsert" && !isInsert)
                        return;
                    foreach (BsonElement element in operand.AsBsonDocument)
                        SetValue(document, element.Name, element.Value);
                    return;

                case "$unset":
                    foreach (BsonElement element in operand.AsBsonDocument)
                        UnsetValue(document, element.Name);
                    return;

                case "$inc":
                    foreach (BsonElement element in operand.AsBsonDocument)
                        SetValue(document, element.Name, Add(GetOrZero(document, element.Name), element.Value));
                    return;

                case "$mul":
                    foreach (BsonElement element in operand.AsBsonDocument)
                        SetValue(document, element.Name, Multiply(GetOrZero(document, element.Name), element.Value));
                    return;

                case "$min":
                    foreach (BsonElement element in operand.AsBsonDocument)
                        if (!TryGetValue(document, element.Name, out BsonValue current) || BsonQuery.CompareValues(element.Value, current) < 0)
                            SetValue(document, element.Name, element.Value);
                    return;

                case "$max":
                    foreach (BsonElement element in operand.AsBsonDocument)
                        if (!TryGetValue(document, element.Name, out BsonValue current) || BsonQuery.CompareValues(element.Value, current) > 0)
                            SetValue(document, element.Name, element.Value);
                    return;

                case "$push":
                    foreach (BsonElement element in operand.AsBsonDocument)
                        Push(document, element.Name, element.Value, prepend: false);
                    return;

                case "$addToSet":
                    foreach (BsonElement element in operand.AsBsonDocument)
                        AddToSet(document, element.Name, element.Value);
                    return;

                case "$pull":
                    foreach (BsonElement element in operand.AsBsonDocument)
                        Pull(document, element.Name, element.Value);
                    return;

                case "$pullAll":
                    foreach (BsonElement element in operand.AsBsonDocument)
                        foreach (BsonValue item in element.Value.AsBsonArray)
                            Pull(document, element.Name, item);
                    return;

                case "$pop":
                    foreach (BsonElement element in operand.AsBsonDocument)
                        Pop(document, element.Name, element.Value.ToInt32());
                    return;

                case "$currentDate":
                    foreach (BsonElement element in operand.AsBsonDocument)
                        SetValue(document, element.Name, new BsonDateTime(DateTime.UtcNow));
                    return;

                case "$rename":
                    foreach (BsonElement element in operand.AsBsonDocument)
                    {
                        if (!TryGetValue(document, element.Name, out BsonValue value))
                            continue;
                        UnsetValue(document, element.Name);
                        SetValue(document, element.Value.AsString, value);
                    }
                    return;

                default:
                    throw new NotSupportedException($"Local store does not implement update operator '{name}'.");
            }
        }

        private static void ApplyStage(BsonDocument document, BsonDocument stage)
        {
            if (stage.ElementCount != 1)
                throw new NotSupportedException("Local store only implements single-operator pipeline stages.");

            BsonElement element = stage.GetElement(0);

            switch (element.Name)
            {
                case "$set":
                case "$addFields":
                    foreach (BsonElement field in element.Value.AsBsonDocument)
                        SetValue(document, field.Name, EvaluateField(document, field.Value));
                    return;

                case "$unset":
                    if (element.Value.IsBsonArray)
                    {
                        foreach (BsonValue path in element.Value.AsBsonArray)
                            UnsetValue(document, path.AsString);
                    }
                    else
                    {
                        UnsetValue(document, element.Value.AsString);
                    }
                    return;

                case "$replaceWith":
                case "$replaceRoot":
                {
                    BsonValue root = element.Name == "$replaceRoot"
                        ? element.Value.AsBsonDocument["newRoot"]
                        : element.Value;
                    if (!root.IsString)
                        throw new NotSupportedException("Local store only implements $replaceWith with a field path.");

                    BsonValue target = BsonQuery.EvaluateExpressionValue(document, root);
                    if (!target.IsBsonDocument)
                        throw new NotSupportedException("Local store $replaceWith target is not a document.");

                    document.Clear();
                    document.AddRange(target.AsBsonDocument);
                    return;
                }

                case "$project":
                    throw new NotSupportedException("Local store does not implement $project pipeline stages.");

                default:
                    throw new NotSupportedException($"Local store does not implement pipeline stage '{element.Name}'.");
            }
        }

        private static BsonValue EvaluateField(BsonDocument document, BsonValue value) =>
            value.IsString && value.AsString.StartsWith('$')
                ? BsonQuery.EvaluateExpressionValue(document, value)
                : value;

        private static void Push(BsonDocument document, string path, BsonValue operand, bool prepend)
        {
            BsonArray array = GetOrCreateArray(document, path);
            List<BsonValue> values = [];
            int? position = null;

            if (operand.IsBsonDocument && operand.AsBsonDocument.Contains("$each"))
            {
                values.AddRange(operand.AsBsonDocument["$each"].AsBsonArray);
                if (operand.AsBsonDocument.TryGetValue("$position", out BsonValue index))
                    position = index.ToInt32();
            }
            else
            {
                values.Add(operand);
            }

            if (position is int at)
            {
                for (int i = 0; i < values.Count; i++)
                    array.Insert(Math.Clamp(at + i, 0, array.Count), values[i]);
            }
            else if (prepend)
            {
                for (int i = 0; i < values.Count; i++)
                    array.Insert(i, values[i]);
            }
            else
            {
                array.AddRange(values);
            }

            SetValue(document, path, array);
        }

        private static void AddToSet(BsonDocument document, string path, BsonValue operand)
        {
            BsonArray array = GetOrCreateArray(document, path);
            IEnumerable<BsonValue> values = operand.IsBsonDocument && operand.AsBsonDocument.Contains("$each")
                ? operand.AsBsonDocument["$each"].AsBsonArray
                : [operand];

            foreach (BsonValue value in values)
            {
                if (!array.Any(existing => BsonQuery.AnyEquals(existing, value)))
                    array.Add(value);
            }

            SetValue(document, path, array);
        }

        private static void Pull(BsonDocument document, string path, BsonValue condition)
        {
            BsonArray array = GetOrCreateArray(document, path);

            for (int i = array.Count - 1; i >= 0; i--)
            {
                BsonValue element = array[i];
                bool remove;

                if (condition.IsBsonDocument && condition.AsBsonDocument.ElementCount > 0 && condition.AsBsonDocument.GetElement(0).Name.StartsWith('$'))
                {
                    BsonDocument probe = new() { { "value", element.DeepClone() } };
                    remove = BsonQuery.Matches(probe, new BsonDocument("value", condition));
                }
                else if (condition.IsBsonDocument)
                {
                    remove = element.IsBsonDocument && BsonQuery.Matches(element.AsBsonDocument, condition.AsBsonDocument);
                }
                else
                {
                    remove = BsonQuery.AnyEquals(element, condition);
                }

                if (remove)
                    array.RemoveAt(i);
            }

            SetValue(document, path, array);
        }

        private static void Pop(BsonDocument document, string path, int direction)
        {
            BsonArray array = GetOrCreateArray(document, path);
            if (array.Count > 0)
                array.RemoveAt(direction < 0 ? 0 : array.Count - 1);
            SetValue(document, path, array);
        }

        private static BsonArray GetOrCreateArray(BsonDocument document, string path)
        {
            if (TryGetValue(document, path, out BsonValue current))
                return current.IsBsonArray ? current.AsBsonArray : [];

            BsonArray array = [];
            SetValue(document, path, array);
            return array;
        }

        public static bool TryGetValue(BsonValue root, string path, out BsonValue value)
        {
            string[] segments = path.Split('.');
            BsonValue current = root;

            for (int i = 0; i < segments.Length; i++)
            {
                if (current.IsBsonDocument && current.AsBsonDocument.TryGetValue(segments[i], out BsonValue next))
                {
                    current = next;
                    continue;
                }

                if (current.IsBsonArray && int.TryParse(segments[i], out int index) && index >= 0 && index < current.AsBsonArray.Count)
                {
                    current = current.AsBsonArray[index];
                    continue;
                }

                value = BsonNull.Value;
                return false;
            }

            value = current;
            return true;
        }

        public static void SetValue(BsonDocument document, string path, BsonValue value)
        {
            string[] segments = path.Split('.');
            BsonValue current = document;

            for (int i = 0; i < segments.Length; i++)
            {
                bool last = i == segments.Length - 1;

                if (current.IsBsonDocument)
                {
                    BsonDocument container = current.AsBsonDocument;

                    if (last)
                    {
                        container[segments[i]] = value;
                        return;
                    }

                    if (!container.TryGetValue(segments[i], out BsonValue next) || (!next.IsBsonDocument && !next.IsBsonArray))
                    {
                        BsonDocument created = [];
                        container[segments[i]] = created;
                        current = created;
                    }
                    else
                    {
                        current = next;
                    }

                    continue;
                }

                if (current.IsBsonArray)
                {
                    BsonArray array = current.AsBsonArray;

                    if (!int.TryParse(segments[i], out int index) || index < 0)
                        throw new NotSupportedException($"Local store cannot address '{path}' inside an array by a non-numeric segment.");

                    while (array.Count <= index)
                        array.Add(BsonNull.Value);

                    if (last)
                    {
                        array[index] = value;
                        return;
                    }

                    if (!array[index].IsBsonDocument && !array[index].IsBsonArray)
                        array[index] = new BsonDocument();

                    current = array[index];
                    continue;
                }

                throw new NotSupportedException($"Local store cannot set '{path}': parent value is {current.BsonType}.");
            }
        }

        public static void UnsetValue(BsonDocument document, string path)
        {
            int lastDot = path.LastIndexOf('.');
            string parentPath = lastDot < 0 ? string.Empty : path[..lastDot];
            string leaf = lastDot < 0 ? path : path[(lastDot + 1)..];

            BsonValue parent = document;
            if (parentPath.Length > 0 && !TryGetValue(document, parentPath, out parent))
                return;

            if (parent.IsBsonDocument)
                parent.AsBsonDocument.Remove(leaf);
            else if (parent.IsBsonArray && int.TryParse(leaf, out int index) && index >= 0 && index < parent.AsBsonArray.Count)
                parent.AsBsonArray.RemoveAt(index);
        }

        private static BsonValue GetOrZero(BsonDocument document, string path) =>
            TryGetValue(document, path, out BsonValue value) && value.IsNumeric ? value : BsonInt32.Zero;

        private static BsonValue Add(BsonValue left, BsonValue right) => left.BsonType switch
        {
            BsonType.Int32 when right.IsInt32 => left.AsInt32 + right.AsInt32,
            BsonType.Int32 when right.IsInt64 => (long)left.AsInt32 + right.AsInt64,
            BsonType.Int64 when right.IsInt32 => left.AsInt64 + right.AsInt32,
            BsonType.Int64 when right.IsInt64 => left.AsInt64 + right.AsInt64,
            BsonType.Decimal128 when right.IsDecimal128 => (decimal)left.AsDecimal128 + (decimal)right.AsDecimal128,
            _ => left.ToDouble() + right.ToDouble()
        };

        private static BsonValue Multiply(BsonValue left, BsonValue right) => left.BsonType switch
        {
            BsonType.Int32 when right.IsInt32 => left.AsInt32 * right.AsInt32,
            BsonType.Int32 when right.IsInt64 => (long)left.AsInt32 * right.AsInt64,
            BsonType.Int64 when right.IsInt32 => left.AsInt64 * right.AsInt32,
            BsonType.Int64 when right.IsInt64 => left.AsInt64 * right.AsInt64,
            BsonType.Decimal128 when right.IsDecimal128 => (decimal)left.AsDecimal128 * (decimal)right.AsDecimal128,
            _ => left.ToDouble() * right.ToDouble()
        };
    }
}
