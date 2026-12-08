// Copyright (c) 2025-2026 Stephen Shaw and contributors
// Licensed under the MIT License. See LICENSE file in the project root for full license information.

namespace TagLibSharp2.Tests;

/// <summary>
/// The test data builders: one builder for each format structure, so a test never encodes a structure itself.
/// </summary>
/// <remarks>
/// Each format family has its own nested classes in its own file in Kit/Builders (<c>TestBuilders.Id3.cs</c>,
/// <c>TestBuilders.Xiph.cs</c>, ...), next to the larger per-format builders (<c>Mp4TestBuilder</c>,
/// <c>AsfTestBuilder</c>, <c>ImageTestBuilder</c>, ...). They build on the primitives in <see cref="Kit.Nesting"/> and
/// <see cref="Kit.Syncsafe"/>. A test may compose builders into its own fixture (a malformed size, a chunk order), but
/// a structure encoded in a test class is a second copy: add a parameter to its builder instead.
/// </remarks>
public static partial class TestBuilders;
