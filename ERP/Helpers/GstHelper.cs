using System;
using System.Collections.Generic;

namespace ERP.Helpers;

public static class GstHelper
{
    private static readonly Dictionary<string, string> StateToCodeMap = new(StringComparer.OrdinalIgnoreCase)
    {
        { "Jammu & Kashmir", "01" }, { "Jammu and Kashmir", "01" }, { "Himachal Pradesh", "02" }, { "Punjab", "03" },
        { "Chandigarh", "04" }, { "Uttarakhand", "05" }, { "Haryana", "06" }, { "Delhi", "07" },
        { "Rajasthan", "08" }, { "Uttar Pradesh", "09" }, { "Bihar", "10" }, { "Sikkim", "11" },
        { "Arunachal Pradesh", "12" }, { "Nagaland", "13" }, { "Manipur", "14" }, { "Mizoram", "15" },
        { "Tripura", "16" }, { "Meghalaya", "17" }, { "Assam", "18" }, { "West Bengal", "19" },
        { "Jharkhand", "20" }, { "Odisha", "21" }, { "Orissa", "21" }, { "Chhattisgarh", "22" },
        { "Madhya Pradesh", "23" }, { "Gujarat", "24" }, { "Daman & Diu", "25" }, { "Dadra & Nagar Haveli", "26" },
        { "Maharashtra", "27" }, { "Andhra Pradesh", "28" }, { "Karnataka", "29" }, { "Goa", "30" },
        { "Lakshadweep", "31" }, { "Kerala", "32" }, { "Tamil Nadu", "33" }, { "Tamilnadu", "33" },
        { "Puducherry", "34" }, { "Pondicherry", "34" }, { "Andaman & Nicobar", "35" }, { "Telangana", "36" },
        { "Andhra Pradesh (New)", "37" }, { "Ladakh", "38" }
    };

    public static string? ExtractStateCode(string? gstNumber, string? stateName)
    {
        if (!string.IsNullOrWhiteSpace(gstNumber))
        {
            var trimmed = gstNumber.Trim();
            if (trimmed.Length >= 2 && char.IsDigit(trimmed[0]) && char.IsDigit(trimmed[1]))
            {
                return trimmed.Substring(0, 2);
            }
        }

        if (!string.IsNullOrWhiteSpace(stateName))
        {
            var trimmedState = stateName.Trim();
            if (trimmedState.Length == 2 && char.IsDigit(trimmedState[0]) && char.IsDigit(trimmedState[1]))
            {
                return trimmedState;
            }

            if (StateToCodeMap.TryGetValue(trimmedState, out var code))
            {
                return code;
            }

            foreach (var kvp in StateToCodeMap)
            {
                if (trimmedState.Contains(kvp.Key, StringComparison.OrdinalIgnoreCase) || kvp.Key.Contains(trimmedState, StringComparison.OrdinalIgnoreCase))
                {
                    return kvp.Value;
                }
            }
        }

        return null;
    }

    public static bool IsIntraState(string? companyState, string? companyGst, string? partyState, string? partyGst)
    {
        var compCode = ExtractStateCode(companyGst, companyState);
        var partyCode = ExtractStateCode(partyGst, partyState);

        if (!string.IsNullOrEmpty(compCode) && !string.IsNullOrEmpty(partyCode))
        {
            return string.Equals(compCode, partyCode, StringComparison.OrdinalIgnoreCase);
        }

        if (!string.IsNullOrWhiteSpace(companyState) && !string.IsNullOrWhiteSpace(partyState))
        {
            return string.Equals(companyState.Trim(), partyState.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    public static List<(string Code, string Name)> GetStandardIndianStates()
    {
        return new List<(string Code, string Name)>
        {
            ("01", "Jammu & Kashmir"),
            ("02", "Himachal Pradesh"),
            ("03", "Punjab"),
            ("04", "Chandigarh"),
            ("05", "Uttarakhand"),
            ("06", "Haryana"),
            ("07", "Delhi"),
            ("08", "Rajasthan"),
            ("09", "Uttar Pradesh"),
            ("10", "Bihar"),
            ("11", "Sikkim"),
            ("12", "Arunachal Pradesh"),
            ("13", "Nagaland"),
            ("14", "Manipur"),
            ("15", "Mizoram"),
            ("16", "Tripura"),
            ("17", "Meghalaya"),
            ("18", "Assam"),
            ("19", "West Bengal"),
            ("20", "Jharkhand"),
            ("21", "Odisha"),
            ("22", "Chhattisgarh"),
            ("23", "Madhya Pradesh"),
            ("24", "Gujarat"),
            ("25", "Daman & Diu"),
            ("26", "Dadra & Nagar Haveli"),
            ("27", "Maharashtra"),
            ("28", "Andhra Pradesh"),
            ("29", "Karnataka"),
            ("30", "Goa"),
            ("31", "Lakshadweep"),
            ("32", "Kerala"),
            ("33", "Tamil Nadu"),
            ("34", "Puducherry"),
            ("35", "Andaman & Nicobar Islands"),
            ("36", "Telangana"),
            ("37", "Andhra Pradesh (New)"),
            ("38", "Ladakh")
        };
    }
}
