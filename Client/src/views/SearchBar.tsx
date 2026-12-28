import { Button, CloseButton, Input, MantineThemeProvider, Pill, Popover, Stack } from '@mantine/core';
import type { FilterField, SearchTexts, Value } from '../api';
import type { ControlProps } from '../registry';
import { resolveControl } from '../registry';
import { display, filterText } from '../display';

export interface SearchBarProps {
  /** Whether there is a quick search next to the filters. */
  searchable: boolean;
  search: string;
  onSearch: (text: string) => void;
  fields: FilterField[];
  /** What each filter filters by, by name; null or missing: nothing. */
  values: Record<string, Value>;
  onFilter: (name: string, value: Value) => void;
  /** Empties the search and every filter. */
  onClear: () => void;
  owner: ControlProps['owner'];
  texts: SearchTexts;
}

// The dropdowns of controls in the filter popover stay inside it: outside, a click on them would close it.
const inPopover = {
  components: {
    Combobox: { defaultProps: { withinPortal: false } },
    Popover: { defaultProps: { withinPortal: false } },
  },
};

/**
 * Search and filters of a list in one bar: the quick search, a chip for every filter in use and a button that opens
 * the inputs of all filters.
 */
export function SearchBar({ searchable, search, onSearch, fields, values, onFilter, onClear, owner, texts }: SearchBarProps) {
  const used = fields.filter(f => filterText(values[f.name] ?? null) !== undefined);
  if (!searchable && fields.length === 0) return null;

  return (
    <div className="not-search" role="search">
      {searchable && (
        <>
          <Icon path="M10.5 10.5 14 14M12 7A5 5 0 1 1 2 7a5 5 0 0 1 10 0Z" />
          <Input className="not-search__text" variant="unstyled" size="sm" placeholder={texts.search} aria-label={texts.search}
            value={search} onChange={e => onSearch(e.currentTarget.value)} />
        </>
      )}
      {used.map(f => (
        <Pill key={f.name} className="not-search__chip" size="md" withRemoveButton onRemove={() => onFilter(f.name, null)}
          removeButtonProps={{ 'aria-label': texts.removeFilter.replace('{0}', f.title), 'aria-hidden': false, tabIndex: 0 }}>
          {f.title}: {display(values[f.name], f)}
        </Pill>
      ))}
      <div className="not-search__commands">
        {(search !== '' || used.length > 0) && <CloseButton size="md" aria-label={texts.clear} title={texts.clear} onClick={onClear} />}
        {fields.length > 0 && (
          <Popover position="bottom-end" width={320} shadow="md" trapFocus returnFocus>
            <Popover.Target>
              <Button size="compact-md" variant={used.length > 0 ? 'light' : 'subtle'} leftSection={<Icon path="M2 3.5h12M4.5 8h7M7 12.5h2" />}>
                {texts.filter}{used.length > 0 && ` (${used.length})`}
              </Button>
            </Popover.Target>
            <Popover.Dropdown>
              <MantineThemeProvider theme={inPopover}>
                <Stack gap="sm">
                  {fields.map(f => {
                    const Control = resolveControl(f);
                    return <Control key={f.name} field={f} label={f.title} mode="filter" readOnly={false} owner={owner}
                      value={values[f.name] ?? null} onChange={v => onFilter(f.name, v)} />;
                  })}
                </Stack>
              </MantineThemeProvider>
            </Popover.Dropdown>
          </Popover>
        )}
      </div>
    </div>
  );
}

function Icon({ path }: { path: string }) {
  return (
    <svg className="not-search__icon" width="16" height="16" viewBox="0 0 16 16" fill="none" stroke="currentColor" strokeWidth="1.5"
      strokeLinecap="round" aria-hidden="true">
      <path d={path} />
    </svg>
  );
}
