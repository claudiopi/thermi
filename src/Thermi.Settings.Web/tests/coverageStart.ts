import { clearPageCoverage, measured } from './coverage';

export default function start(): void {
  if (measured) {
    clearPageCoverage();
  }
}
