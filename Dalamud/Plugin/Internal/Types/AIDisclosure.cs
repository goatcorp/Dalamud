using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json.Serialization;

namespace Dalamud.Plugin.Internal.Types
{
    /// <summary>
    /// The level of AI used for plugin development.
    /// </summary>
    public enum AIUsageCode
    {
        /// <summary>
        /// No AI used.
        /// </summary>
        None,

        /// <summary>
        /// AI autocomplete or inline suggestions only. The human writes all code; AI occasionally completes a line or block. Does not require disclosure.
        /// </summary>
        Hint,

        /// <summary>
        /// Human-led. AI is used on demand for specific tasks.
        /// </summary>
        Assist,

        /// <summary>
        /// Active human-AI collaboration throughout.
        /// </summary>
        Pair,

        /// <summary>
        /// AI implements while the human plans and reviews. 
        /// </summary>
        Copilot,

        /// <summary>
        /// AI acts autonomously with minimal human direction.
        /// </summary>
        Auto,
    }

    /// <summary>
    /// Structure for AI Usage Disclosures.
    /// </summary>
    /// <param name="code">The level used.</param>
    /// <param name="assets">Whether AI-generated assets were used.</param>
    /// <param name="context">User-specified context behind usage.</param>
    public class AIDisclosure(string code, bool assets, string? context)
    {
        /// <summary>
        /// Gets or sets the level of AI used for code.
        /// </summary>
        public string Code
        {
            get { return code; }
            set { code = value.ToLowerInvariant(); }
        }

        /// <summary>
        /// Gets a value indicating whether AI-generated assets were used.
        /// </summary>
        public bool Assets { get; init; } = assets;

        /// <summary>
        /// Gets a value showing the context provided by the developer on AI usage.
        /// </summary>
        public string? Context { get; init; } = context;

        /// <summary>
        /// Gets a score of the AI usage to translate easily for filtering.
        /// </summary>
        public AIUsageCode AIUsageScore
        {
            get
            {
                if (Enum.TryParse<AIUsageCode>(this.Code, out var code))
                {
                    return code;
                }
                else
                {
                    return AIUsageCode.None;
                }
            }
        }
    }
}
