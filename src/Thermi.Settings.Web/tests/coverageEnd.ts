import { measured, reportPageCoverage } from './coverage';

export default async function end(): Promise<void> {
  if (measured) {
    await reportPageCoverage();
  }
}
