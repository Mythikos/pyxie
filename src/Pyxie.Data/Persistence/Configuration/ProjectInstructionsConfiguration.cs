using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using Pyxie.Data.Entities;
using Pyxie.Data.Limits;

namespace Pyxie.Data.Persistence.Configuration;

/// <summary>Creates the singleton revision that even the first two concurrent instruction edits must match.</summary>
public sealed class ProjectInstructionsConfiguration : IEntityTypeConfiguration<ProjectInstructions>
{
	/// <inheritdoc/>
	public void Configure(EntityTypeBuilder<ProjectInstructions> builder)
	{
		builder.HasKey(settings => settings.Id);
		builder.Property(settings => settings.Id).ValueGeneratedNever();
		builder.Property(settings => settings.Worker).HasMaxLength(PyxieLimits.MaxInstructionTemplateLength);
		builder.Property(settings => settings.Reviewer).HasMaxLength(PyxieLimits.MaxInstructionTemplateLength);
		builder.Property(settings => settings.Challenger).HasMaxLength(PyxieLimits.MaxInstructionTemplateLength);
		builder.HasData(new ProjectInstructions());
	}
}
