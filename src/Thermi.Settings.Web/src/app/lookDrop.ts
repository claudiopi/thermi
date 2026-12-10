import type { DragEvent } from 'react';

/** Lets a look file dropped on the window be read, for the overlay the list's row is on, as one pasted. */
export const lookDrop = (wear: (text: string) => void) => ({
  onDragOver: (event: DragEvent): void => {
    if (event.dataTransfer.types.includes('Files')) {
      event.preventDefault();
    }
  },
  onDrop: (event: DragEvent): void => {
    const file = event.dataTransfer.files[0];
    if (file !== undefined) {
      event.preventDefault();
      void file.text().then(wear);
    }
  },
});
