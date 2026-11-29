"""Pack a sandbox --position-frames run for the offline city viewer."""

import argparse
import json
from pathlib import Path


STATE_ORDER = ('alive', 'infected', 'collapsed', 'turned', 'dead', 'fled', 'sheltering')


def export(run_directory, site_index, person_id):
    summary = json.loads((run_directory / 'summary.json').read_text(encoding='utf-8'))
    site = summary['RenderCity']
    days = summary['Days']
    tick_seconds = summary['TickSeconds']
    resident_count = next(city['Persons'] for city in summary['Cities'] if city['Id'] == site)
    samples = []
    counts = []
    with (run_directory / 'positions.ndjson').open(encoding='utf-8') as source:
        for hour, line in enumerate(source, 1):
            frame = json.loads(line)
            people = frame['people']
            if frame['city'] != site or len(people) != resident_count:
                raise ValueError(f'Wrong city or resident count at hour {hour}')
            states = [0] * len(STATE_ORDER)
            for _, _, _, state in people:
                states[state] += 1
            _, x, z, state = next(person for person in people if person[0] == person_id)
            samples.append([frame['tick'] * tick_seconds, frame['day'], frame['fraction'], x, z, state])
            counts.append(states)

    if len(samples) != days * 24:
        raise ValueError(f'Expected {days * 24} hourly samples, got {len(samples)}')
    seconds_per_hour = samples[0][0]
    if any(sample[0] != hour * seconds_per_hour for hour, sample in enumerate(samples, 1)):
        raise ValueError('Position samples are not spaced one hour apart')

    return {
        'source': 'Game clock and population model (hourly sandbox replay)',
        'seed': summary['Seed'],
        'site': site,
        'siteIndex': site_index,
        'personId': person_id,
        'days': days,
        'secondsPerDay': seconds_per_hour * 24,
        'stateOrder': STATE_ORDER,
        'samples': samples,
        'counts': counts,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('run_directory', type=Path)
    parser.add_argument('--site-index', type=int, default=0, help='Site index in the viewer build')
    parser.add_argument('--person-id', type=int, default=0, help='Resident ID for the position series')
    args = parser.parse_args()
    payload = export(args.run_directory, args.site_index, args.person_id)
    output = args.run_directory / 'population.json'
    output.write_text(json.dumps(payload, separators=(',', ':')) + '\n', encoding='utf-8')
    print(f'{output}: {len(payload["samples"])} hours, {sum(payload["counts"][0])} residents')


if __name__ == '__main__':
    main()
