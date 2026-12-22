using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace ExpandedLib.Catalogues;

/// <summary>One stack a job takes or gives, as its file declares it.</summary>
/// <param name="Type"><c>item</c>, <c>block</c> or <see cref="Metal"/>.</param>
/// <param name="Code">Collectible code, wildcards allowed on an input only; the bare metal key for a metal.</param>
/// <param name="Quantity">How many, units for a metal. At least one.</param>
/// <param name="Name">Name the wildcard's match is stored under, as a grid recipe names it; null for none.</param>
/// <param name="AllowedVariants">The variants the wildcard may match; null for any.</param>
public sealed record JobStack(
  string Type,
  string Code,
  int Quantity = 1,
  string? Name = null,
  string[]? AllowedVariants = null
) {
  /// <summary>The <see cref="Type"/> of a molten metal counted in units.</summary>
  public const string Metal = "metal";

  /// <summary>Whether the stack is a molten metal, which no collectible stands for.</summary>
  public bool IsMetal => Type == Metal;

  /// <summary>The engine ingredient the stack stands for, unresolved; never resolve a metal's. A wildcard that allows one variant stands for
  /// that variant's code, as the game expands such a grid recipe, so it resolves to a stack.</summary>
  public CraftingRecipeIngredient ToIngredient() =>
    Code.Contains('*') && AllowedVariants is [string only]
      ? new() {
        Type = Kind,
        Code = new AssetLocation(Code.Replace("*", only)),
        StackSize = Quantity,
      }
      : new() {
        Type = Kind,
        Code = new AssetLocation(Code),
        StackSize = Quantity,
        Name = Name,
        AllowedVariants = AllowedVariants,
      };

  private EnumItemClass Kind =>
    Type == "block" ? EnumItemClass.Block : EnumItemClass.Item;
}

/// <summary>Where a job's piece sits on its machine and how it is turned there.</summary>
/// <param name="Origin">Where the centre of the piece's shape stands, voxels of the machine's frame facing north.</param>
/// <param name="Rotation">The piece's turn about X, then Y, then Z, degrees.</param>
/// <param name="Output">The finished part's further turn, degrees; null when its shape shares the piece's frame.</param>
public sealed record JobPose(float[] Origin, float[] Rotation, float[]? Output);

/// <summary>How a job is shown on its machine: the seat, the pose, the boxes, the help line.</summary>
/// <param name="Seat">The machine's seat the piece is held in, such as <c>vice</c> or <c>top</c>; null for the machine's
/// default.</param>
/// <param name="Pose">The piece's pose in its seat; null for the seat's own.</param>
/// <param name="Turned">Whether the piece lies turned over.</param>
/// <param name="BlankBoxes">Selection boxes of the piece while worked, voxels of the machine's frame; null for none.</param>
/// <param name="OutputBoxes">Selection boxes of the finished part; null for none.</param>
/// <param name="Help">Lang key of a line the machine shows for the job; null for none.</param>
/// <param name="Carrier">Shape that holds the piece on the machine; null for none.</param>
/// <param name="Clip">Animation the machine plays while the job is worked; null for the machine's own.</param>
/// <param name="Stroke">Travel of the machine's moving part, voxels; 0 for the machine's own.</param>
/// <param name="Tooling">Shape or item drawn as the tooling; null for none.</param>
/// <param name="Filling">Shape drawn as the piece's filling; null for none.</param>
public sealed record JobShow(
  string? Seat = null,
  JobPose? Pose = null,
  bool Turned = false,
  float[][]? BlankBoxes = null,
  float[][]? OutputBoxes = null,
  string? Help = null,
  string? Carrier = null,
  string? Clip = null,
  float Stroke = 0f,
  string? Tooling = null,
  string? Filling = null
) {
  /// <summary>The first field set of those that draw the piece in a seat; null for none.</summary>
  internal string? Drawn =>
    Pose != null ? "pose"
    : Turned ? "turned"
    : BlankBoxes != null || OutputBoxes != null ? "boxes"
    : null;

  /// <summary>The show of a job that declares none.</summary>
  public static JobShow None { get; } = new();
}

/// <summary>What a job needs besides its inputs; every field optional.</summary>
/// <param name="Tool">Item code of the tool or tooling the machine must hold, wildcards allowed; null for none.</param>
/// <param name="Tier">Least tool tier; 0 for any.</param>
/// <param name="Torque">Least torque at the machine's input, N m; 0 for none.</param>
/// <param name="Temperature">Least temperature of the input, degrees C; 0 for none.</param>
public sealed record JobNeeds(
  string? Tool = null,
  int Tier = 0,
  float Torque = 0f,
  float Temperature = 0f
) {
  /// <summary>The needs of a job that declares none.</summary>
  public static JobNeeds None { get; } = new();
}

/// <summary>
/// One way a machine turns inputs into outputs, in the envelope every machine shares. Only <see cref="Work"/> differs
/// by machine; the schema the machine names in its <see cref="JobMachine"/> checks it.
/// </summary>
/// <param name="Id">Domain-qualified id. Stable: a part-worked piece stores it.</param>
/// <param name="Machine">The machine key, a <see cref="JobMachine.Key"/>.</param>
/// <param name="Inputs">What the job takes, the worked piece first. At least one.</param>
/// <param name="Outputs">What it gives, the made part first. At least one.</param>
/// <param name="Byproducts">What it sheds beside the outputs; empty for none.</param>
/// <param name="Needs">What it needs besides its inputs.</param>
/// <param name="Show">How it is shown on the machine.</param>
/// <param name="Work">The machine's own part, checked by the machine's work schema; null when the schema takes none.</param>
/// <param name="Aliases">Older keys the job answers to, such as the grid recipe name a save stored; empty for none.</param>
/// <param name="Name">Plain name of the job for logs and authoring tools; null to use the id.</param>
public sealed record Job(
  string Id,
  string Machine,
  JobStack[] Inputs,
  JobStack[] Outputs,
  JobStack[] Byproducts,
  JobNeeds Needs,
  JobShow Show,
  JsonObject? Work,
  string[] Aliases,
  string? Name = null
) {
  /// <summary>The schema this build writes and reads up to.</summary>
  public const int CurrentSchema = SpecSchema.First;

  /// <summary>Whether <paramref name="key"/> names this job: its id or one of its aliases, ignoring case.</summary>
  public bool Answers(string? key) =>
    key != null
    && (
      string.Equals(Id, key, StringComparison.OrdinalIgnoreCase)
      || Aliases.Any(a =>
        string.Equals(a, key, StringComparison.OrdinalIgnoreCase)
      )
    );

  /// <summary>The worked piece, the first input.</summary>
  public JobStack Piece => Inputs[0];

  /// <summary>The made part, the first output.</summary>
  public JobStack Product => Outputs[0];
}

/// <summary>A job's stacks resolved against one world.</summary>
/// <param name="Job">The job.</param>
/// <param name="Inputs">The inputs as engine ingredients, in the job's order; an input that resolved to nothing is kept
/// with a null <see cref="CraftingRecipeIngredient.ResolvedItemStack"/>, as a metal is.</param>
/// <param name="Outputs">The outputs, likewise.</param>
/// <param name="Byproducts">The byproducts, likewise.</param>
public sealed record ResolvedJob(
  Job Job,
  CraftingRecipeIngredient[] Inputs,
  CraftingRecipeIngredient[] Outputs,
  CraftingRecipeIngredient[] Byproducts
) {
  /// <summary>The worked piece, the first input.</summary>
  public CraftingRecipeIngredient Piece => Inputs[0];

  /// <summary>The made part, the first output.</summary>
  public CraftingRecipeIngredient Output => Outputs[0];

  /// <summary>Whether <paramref name="stack"/> can be the job's worked piece; the count is not checked.</summary>
  public bool Takes(ItemStack? stack) =>
    stack?.Collectible != null
    && !Job.Piece.IsMetal
    && Piece.SatisfiesAsIngredient(stack, false);

  /// <summary>Whether <paramref name="stack"/> is the job's made part, by collectible code.</summary>
  public bool Makes(ItemStack? stack) =>
    stack?.Collectible != null
    && Output.ResolvedItemStack?.Collectible.Code == stack.Collectible.Code;

  internal static ResolvedJob Resolve(Job job, IWorldAccessor world) =>
    new(
      job,
      [.. job.Inputs.Select(s => ResolveOne(s, job, world))],
      [.. job.Outputs.Select(s => ResolveOne(s, job, world))],
      [.. job.Byproducts.Select(s => ResolveOne(s, job, world))]
    );

  private static CraftingRecipeIngredient ResolveOne(
    JobStack stack,
    Job job,
    IWorldAccessor world
  ) {
    CraftingRecipeIngredient ingredient = stack.ToIngredient();
    if (!stack.IsMetal)
      ingredient.Resolve(world, "job " + job.Id);
    return ingredient;
  }
}
