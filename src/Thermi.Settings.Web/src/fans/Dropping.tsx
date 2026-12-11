import { Dialog } from '../kit';
import { useText } from '../texts/Texts';

interface DroppingProps {
  /** The fan whose own curve or fixed speed goes. */
  name: string;
  open: boolean;
  onDrop: () => void;
  onClose: () => void;
}

/** Asked before a fan's curve or fixed speed of its own is dropped, as nothing undoes a fan's choice. */
export function Dropping({ name, open, onDrop, onClose }: DroppingProps) {
  const t = useText();
  return (
    <Dialog
      open={open}
      title={t('FanText.DropTitle', name)}
      main={t('FanText.Drop')}
      destroys
      onMain={() => {
        onDrop();
        onClose();
      }}
      cancel={t('FanText.Keep')}
      onCancel={onClose}
    >
      {t('FanText.DropText')}
    </Dialog>
  );
}
