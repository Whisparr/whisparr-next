using FluentValidation;
using NzbDrone.Common.EnvironmentInfo;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Validation;
using NzbDrone.Core.Validation.Paths;
using Whisparr.Http;

namespace Whisparr.Api.V5.Config
{
    [V5ApiController("config/mediamanagement")]
    public class MediaManagementConfigController : ConfigController<MediaManagementConfigResource>
    {
        public MediaManagementConfigController(IConfigService configService,
                                           PathExistsValidator<MediaManagementConfigResource> pathExistsValidator,
                                           FolderChmodValidator<MediaManagementConfigResource> folderChmodValidator,
                                           FolderWritableValidator<MediaManagementConfigResource> folderWritableValidator,
                                           MoviePathValidator<MediaManagementConfigResource> moviePathValidator,
                                           StartupFolderValidator<MediaManagementConfigResource> startupFolderValidator,
                                           SystemFolderValidator<MediaManagementConfigResource> systemFolderValidator,
                                           RootFolderAncestorValidator<MediaManagementConfigResource> rootFolderAncestorValidator,
                                           RootFolderValidator<MediaManagementConfigResource> rootFolderValidator)
            : base(configService)
        {
            SharedValidator.RuleFor(c => c.RecycleBinCleanupDays).GreaterThanOrEqualTo(0);
            SharedValidator.RuleFor(c => c.ChmodFolder).SetValidator(folderChmodValidator).When(c => !string.IsNullOrEmpty(c.ChmodFolder) && (OsInfo.IsLinux || OsInfo.IsOsx));

            SharedValidator.RuleFor(c => c.RecycleBin).IsValidPath()
                                                      .SetValidator(folderWritableValidator)
                                                      .SetValidator(rootFolderValidator)
                                                      .SetValidator(pathExistsValidator)
                                                      .SetValidator(rootFolderAncestorValidator)
                                                      .SetValidator(startupFolderValidator)
                                                      .SetValidator(systemFolderValidator)
                                                      .SetValidator(moviePathValidator)
                                                      .When(c => !string.IsNullOrWhiteSpace(c.RecycleBin));

            SharedValidator.RuleFor(c => c.ScriptImportPath).IsValidPath().When(c => c.UseScriptImport);

            SharedValidator.RuleFor(c => c.MinimumFreeSpaceWhenImporting).GreaterThanOrEqualTo(100);
            SharedValidator.RuleFor(c => c.ManualImportScanPageSize).InclusiveBetween(1, 500);
            SharedValidator.RuleFor(c => c.ManualImportScanMaxSizeMb).GreaterThanOrEqualTo(0);
        }

        protected override MediaManagementConfigResource ToResource(IConfigService model)
        {
            return MediaManagementConfigResourceMapper.ToResource(model);
        }
    }
}
