import { Tab, TabList } from '@fluentui/react-components';
import type { Choice } from './Dropdown';

export interface TabsProps {
  label: string;
  choices: readonly Choice[];
  value: string;
  onChange: (value: string) => void;
}

/** Parts of one page, one shown at a time: the arrows move between the tabs, and the row is one Tab stop. */
export function Tabs({ label, choices, value, onChange }: TabsProps) {
  return (
    <TabList aria-label={label} selectedValue={value} onTabSelect={(_, data) => onChange(String(data.value))}>
      {choices.map((choice) => (
        <Tab key={choice.value} value={choice.value}>
          {choice.text}
        </Tab>
      ))}
    </TabList>
  );
}
