import { Spinner as FluentSpinner, makeStyles, tokens } from '@fluentui/react-components';

export interface WaitingProps {
  /** What Narrator calls the spinner. */
  label: string;
  /** Said beside it once a wait is long; nothing before. */
  still?: string | undefined;
}

const useStyles = makeStyles({
  waiting: { display: 'flex', alignItems: 'center', gap: tokens.spacingHorizontalS, paddingBlock: tokens.spacingVerticalM },
  still: { color: tokens.colorNeutralForeground2 },
});

/** A small spinner for a wait with no measure, and beside it what a long one says. */
export function Waiting({ label, still }: WaitingProps) {
  const styles = useStyles();
  return (
    <div className={styles.waiting}>
      <FluentSpinner size="tiny" aria-label={label} />
      {still !== undefined && (
        <span role="status" className={styles.still}>
          {still}
        </span>
      )}
    </div>
  );
}
