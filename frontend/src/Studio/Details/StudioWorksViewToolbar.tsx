import React from 'react';
import { type IconName } from 'Components/Icon';
import MenuContent from 'Components/Menu/MenuContent';
import ViewMenu from 'Components/Menu/ViewMenu';
import ViewMenuItem from 'Components/Menu/ViewMenuItem';
import PageToolbarButton from 'Components/Page/Toolbar/PageToolbarButton';
import PageToolbarSection from 'Components/Page/Toolbar/PageToolbarSection';
import PageToolbarSeparator from 'Components/Page/Toolbar/PageToolbarSeparator';
import { align, icons } from 'Helpers/Props';
import translate from 'Utilities/String/translate';

interface StudioWorksViewToolbarProps {
  worksView: string;
  allExpanded: boolean;
  expandIcon: IconName;
  onWorksViewSelect: (view: string) => void;
  onPosterOptionsPress: () => void;
  onExpandAllPress: () => void;
}

function StudioWorksViewToolbar({
  worksView,
  allExpanded,
  expandIcon,
  onWorksViewSelect,
  onPosterOptionsPress,
  onExpandAllPress,
}: Readonly<StudioWorksViewToolbarProps>) {
  return (
    <PageToolbarSection alignContent="right">
      {worksView === 'posters' ? (
        <>
          <PageToolbarButton
            label={translate('Options')}
            iconName={icons.POSTER}
            onPress={onPosterOptionsPress}
          />
          <PageToolbarSeparator />
        </>
      ) : null}
      <ViewMenu alignMenu={align.RIGHT}>
        <MenuContent>
          <ViewMenuItem
            name="table"
            selectedView={worksView}
            onPress={onWorksViewSelect}
          >
            {translate('Table')}
          </ViewMenuItem>
          <ViewMenuItem
            name="posters"
            selectedView={worksView}
            onPress={onWorksViewSelect}
          >
            {translate('Posters')}
          </ViewMenuItem>
        </MenuContent>
      </ViewMenu>
      {worksView === 'table' ? (
        <PageToolbarButton
          label={allExpanded ? 'Collapse All' : 'Expand All'}
          iconName={expandIcon}
          onPress={onExpandAllPress}
        />
      ) : null}
    </PageToolbarSection>
  );
}

export default StudioWorksViewToolbar;
