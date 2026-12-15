import 'dart:convert';
import 'dart:io';

import 'package:ax25sdl/ax25sdl.dart';
import 'package:test/test.dart';

/// The Dart tables against the golden JSON tables in spec/json.
///
/// The JSON tables are proved against the golden traces and the TLA+
/// cross-check; this test proves the Dart emitter's output says the same
/// thing, so a Dart-only emitter fault cannot pass unseen.
void main() {
  final jsonDir = _findJsonDir();
  final index = _readJsonObject(jsonDir, 'index.json');
  final entries =
      (index['pages'] as List<dynamic>).cast<Map<String, dynamic>>();

  test('spec/json/index.json lists exactly the registered Dart tables', () {
    _requireKeys('index.json', 'index', index, _indexKeys);
    for (final entry in entries) {
      final kind = entry['kind'];
      final where = 'index entry ${entry['file']}';
      if (kind == 'state') {
        _requireKeys('index.json', where, entry, _indexStateEntryKeys);
      } else if (kind == 'subroutines') {
        _requireKeys('index.json', where, entry, _indexSubroutinesEntryKeys);
      } else {
        fail('index.json: $where: unknown kind ${jsonEncode(kind)}');
      }
    }
    final jsonFiles = entries.map((entry) => entry['file'] as String).toSet();
    expect(
      _dartPages.keys.toSet(),
      equals(jsonFiles),
      reason: 'every page in spec/json/index.json must have a Dart table, '
          'and every Dart table must appear in the index',
    );
  });

  test('source key-set mismatch names source in its message', () {
    const source = SdlSource(spec: 'test_spec', figure: 'figc.test');
    try {
      _checkSource('connected.g.json', 'state Connected', source, {
        'spec': 'test_spec',
        'figure': 'figc.test',
      });
      fail('expected a source key-set mismatch');
    } on TestFailure catch (failure) {
      expect(failure.message, contains('source'));
      expect(failure.message, contains('url'));
    }
  });

  for (final entry in entries) {
    final file = entry['file'] as String;
    test(file, () {
      final page = _dartPages[file];
      if (page == null) {
        fail('$file: no Dart table is registered for this JSON page');
      }
      final json = _readJsonObject(jsonDir, file);
      final kind = json['kind'];
      if (kind == 'state') {
        if (page is! StatePage) {
          fail('$file: JSON page is a state page but the Dart table is '
              '${page.runtimeType}');
        }
        _checkStatePage(file, json, page);
      } else if (kind == 'subroutines') {
        if (page is! SubroutinesPage) {
          fail('$file: JSON page is a subroutine page but the Dart table is '
              '${page.runtimeType}');
        }
        _checkSubroutinesPage(file, json, page);
      } else {
        fail('$file: unknown page kind ${jsonEncode(kind)}');
      }
    });
  }
}

/// Page stem (the .g.json filename) to the generated Dart table it stands for.
/// Kept explicit because Dart has no runtime lookup by generated const name;
/// the index test above fails if this map drifts from spec/json.
final Map<String, Object> _dartPages = {
  'awaiting_connection.g.json': dataLinkAwaitingConnection,
  'awaiting_release.g.json': dataLinkAwaitingRelease,
  'awaiting_v22_connection.g.json': dataLinkAwaitingV22Connection,
  'classes_of_procedures_negotiation_subroutines.g.json':
      managementDataLinkClassesOfProceduresNegotiationSubroutines,
  'connected.g.json': dataLinkConnected,
  'disconnected.g.json': dataLinkDisconnected,
  'duplex_phy_receiver_ready.g.json': duplexPhyReceiverReady,
  'duplex_phy_receiving.g.json': duplexPhyReceiving,
  'duplex_phy_transmitter_ready.g.json': duplexPhyTransmitterReady,
  'duplex_phy_transmitter_start.g.json': duplexPhyTransmitterStart,
  'duplex_phy_transmitting.g.json': duplexPhyTransmitting,
  'link_mux_idle.g.json': linkMuxIdle,
  'link_mux_seized.g.json': linkMuxSeized,
  'link_mux_sieze_pending.g.json': linkMuxSiezePending,
  'link_mux_subroutines.g.json': linkMuxSubroutines,
  'n1_negotiation_subroutines.g.json':
      managementDataLinkN1NegotiationSubroutines,
  'negotiating.g.json': managementDataLinkNegotiating,
  'optional_functions_subroutines.g.json':
      managementDataLinkOptionalFunctionsSubroutines,
  'ready.g.json': managementDataLinkReady,
  'reassembler_ready.g.json': reassemblerReady,
  'reassembler_reassembling_data.g.json': reassemblerReassemblingData,
  'reassembler_reassembling_unit_data.g.json': reassemblerReassemblingUnitData,
  'retry_notification_subroutines.g.json':
      managementDataLinkRetryNotificationSubroutines,
  'simplex_phy_digipeating.g.json': simplexPhyDigipeating,
  'simplex_phy_ready.g.json': simplexPhyReady,
  'simplex_phy_receiver_start.g.json': simplexPhyReceiverStart,
  'simplex_phy_receiving.g.json': simplexPhyReceiving,
  'simplex_phy_subroutines.g.json': simplexPhySubroutines,
  'simplex_phy_transmitter_start.g.json': simplexPhyTransmitterStart,
  'simplex_phy_transmitter_suppression.g.json':
      simplexPhyTransmitterSuppression,
  'simplex_phy_transmitting.g.json': simplexPhyTransmitting,
  'subroutines.g.json': dataLinkSubroutines,
  't1_negotiation_subroutines.g.json':
      managementDataLinkT1NegotiationSubroutines,
  'timer_recovery.g.json': dataLinkTimerRecovery,
  'window_negotiation_subroutines.g.json':
      managementDataLinkWindowNegotiationSubroutines,
};

Directory _findJsonDir() {
  var dir = Directory.current.absolute;
  while (true) {
    for (final relative in const ['spec/json', 'json']) {
      final candidate = Directory('${dir.path}/$relative');
      if (File('${candidate.path}/index.json').existsSync()) {
        return candidate;
      }
    }
    final parent = dir.parent;
    if (parent.path == dir.path) {
      throw StateError(
        'spec/json not found above ${Directory.current.path}; run from the '
        'repository (spec/dart or the repo root)',
      );
    }
    dir = parent;
  }
}

Map<String, dynamic> _readJsonObject(Directory dir, String file) {
  final path = '${dir.path}/$file';
  final decoded = jsonDecode(File(path).readAsStringSync());
  if (decoded is! Map<String, dynamic>) {
    fail('$file: expected a JSON object at $path');
  }
  return decoded;
}

const _indexKeys = {'kind', 'pages'};
const _indexStateEntryKeys = {'file', 'kind', 'machine', 'state', 'figure'};
const _indexSubroutinesEntryKeys = {'file', 'kind', 'machine', 'figure'};
const _statePageKeys = {
  'kind',
  'machine',
  'state',
  'source',
  'transitions',
  'saves',
};
const _subroutinesPageKeys = {'kind', 'machine', 'source', 'subroutines'};
const _sourceKeys = {'spec', 'figure', 'url'};
const _transitionKeys = {
  'id',
  'from',
  'on',
  'guard',
  'actions',
  'next',
  'notes',
  'references',
  'loops',
};
const _actionKeys = {'verb', 'kind'};
const _referenceKeys = {
  'source',
  'cite',
  'quote',
  'path',
  'function',
  'line',
  'note',
};
const _loopKeys = {'start', 'length', 'predicate', 'test_at_end'};
const _subroutineSpecKeys = {'name', 'paths', 'notes', 'references'};
const _subroutinePathKeys = {
  'id',
  'guard',
  'actions',
  'notes',
  'references',
  'loops',
};

/// Assert an object's key set is exactly [expected], allowing (but not
/// requiring) the JSON `$schema` field. A new field in the JSON emitter thus
/// fails here until the Dart cross-check learns to compare it.
void _requireKeys(
  String file,
  String where,
  Map<String, dynamic> json,
  Set<String> expected,
) {
  final actual = json.keys.where((key) => key != r'$schema').toSet();
  final missing = expected.difference(actual).toList()..sort();
  final extra = actual.difference(expected).toList()..sort();
  if (missing.isEmpty && extra.isEmpty) return;
  fail('$file: $where: JSON key set mismatch: missing '
      '${jsonEncode(missing)}, unexpected ${jsonEncode(extra)}');
}

void _requireValue(
    String file, String where, String field, Object? actual, Object? expected) {
  if (actual != expected) {
    fail('$file: $where: $field mismatch: Dart table has '
        '${jsonEncode(actual)}, JSON has ${jsonEncode(expected)}');
  }
}

void _requireInt(
    String file, String where, String field, int actual, int expected) {
  if (actual != expected) {
    fail(
        '$file: $where: $field mismatch: Dart table has $actual, JSON has $expected');
  }
}

void _requireBool(
    String file, String where, String field, bool actual, bool expected) {
  if (actual != expected) {
    fail(
        '$file: $where: $field mismatch: Dart table has $actual, JSON has $expected');
  }
}

void _checkSource(
  String file,
  String where,
  SdlSource source,
  Map<String, dynamic> json,
) {
  _requireKeys(file, '$where, source', json, _sourceKeys);
  _requireValue(file, where, 'source.spec', source.spec, json['spec']);
  _requireValue(file, where, 'source.figure', source.figure, json['figure']);
  _requireValue(file, where, 'source.url', source.url, json['url']);
}

String _guardExpression(List<GuardTerm> terms) => terms
    .map((term) => '${term.negate ? 'not ' : ''}${term.atom.canonical}')
    .join(' and ');

String _termExpression(GuardTerm term) =>
    '${term.negate ? 'not ' : ''}${term.atom.canonical}';

void _checkActions(
  String file,
  String where,
  List<ActionStep> actions,
  List<dynamic> jsonActions,
) {
  if (actions.length != jsonActions.length) {
    fail('$file: $where: action count mismatch: Dart table has '
        '${actions.length}, JSON has ${jsonActions.length}');
  }
  for (var i = 0; i < actions.length; i++) {
    final action = actions[i];
    final jsonAction = jsonActions[i] as Map<String, dynamic>;
    final actionWhere = '$where, action $i';
    _requireKeys(file, actionWhere, jsonAction, _actionKeys);
    _requireValue(
      file,
      actionWhere,
      'verb',
      action.verb.canonical,
      jsonAction['verb'],
    );
    _requireValue(
      file,
      actionWhere,
      'kind',
      action.kind.value,
      jsonAction['kind'],
    );
  }
}

void _checkReferences(
  String file,
  String where,
  List<ImplementationReference> references,
  List<dynamic> jsonReferences,
) {
  if (references.length != jsonReferences.length) {
    fail('$file: $where: reference count mismatch: Dart table has '
        '${references.length}, JSON has ${jsonReferences.length}');
  }
  for (var i = 0; i < references.length; i++) {
    final reference = references[i];
    final jsonRef = jsonReferences[i] as Map<String, dynamic>;
    final refWhere = '$where, reference $i';
    _requireKeys(file, refWhere, jsonRef, _referenceKeys);
    _requireValue(
        file, refWhere, 'source', reference.source, jsonRef['source']);
    _requireValue(file, refWhere, 'cite', reference.cite, jsonRef['cite']);
    _requireValue(file, refWhere, 'quote', reference.quote, jsonRef['quote']);
    _requireValue(file, refWhere, 'path', reference.path, jsonRef['path']);
    _requireValue(
      file,
      refWhere,
      'function',
      reference.function,
      jsonRef['function'],
    );
    _requireInt(file, refWhere, 'line', reference.line, jsonRef['line'] as int);
    _requireValue(file, refWhere, 'note', reference.note, jsonRef['note']);
  }
}

void _checkLoops(
  String file,
  String where,
  List<LoopRange> loops,
  List<dynamic> jsonLoops,
) {
  if (loops.length != jsonLoops.length) {
    fail('$file: $where: loop count mismatch: Dart table has '
        '${loops.length}, JSON has ${jsonLoops.length}');
  }
  for (var i = 0; i < loops.length; i++) {
    final loop = loops[i];
    final jsonLoop = jsonLoops[i] as Map<String, dynamic>;
    final loopWhere = '$where, loop $i';
    _requireKeys(file, loopWhere, jsonLoop, _loopKeys);
    _requireInt(file, loopWhere, 'start', loop.start, jsonLoop['start'] as int);
    _requireInt(
      file,
      loopWhere,
      'length',
      loop.length,
      jsonLoop['length'] as int,
    );
    _requireValue(
      file,
      loopWhere,
      'predicate',
      _termExpression(loop.predicate),
      jsonLoop['predicate'],
    );
    _requireBool(
      file,
      loopWhere,
      'testAtEnd',
      loop.testAtEnd,
      jsonLoop['test_at_end'] as bool,
    );
  }
}

void _checkStatePage(String file, Map<String, dynamic> json, StatePage page) {
  final state = json['state'] as String;
  final pageWhere = 'state $state';
  _requireKeys(file, pageWhere, json, _statePageKeys);
  _requireValue(file, pageWhere, 'machine', page.machine, json['machine']);
  _requireValue(file, pageWhere, 'state', page.state, state);
  _checkSource(
    file,
    pageWhere,
    page.source,
    json['source'] as Map<String, dynamic>,
  );

  final jsonTransitions =
      (json['transitions'] as List<dynamic>).cast<Map<String, dynamic>>();
  if (page.transitions.length != jsonTransitions.length) {
    fail('$file: $pageWhere: transition count mismatch: Dart table has '
        '${page.transitions.length}, JSON has ${jsonTransitions.length}');
  }
  for (var i = 0; i < jsonTransitions.length; i++) {
    final jsonTransition = jsonTransitions[i];
    final transition = page.transitions[i];
    final event = jsonTransition['on'] as String;
    final id = jsonTransition['id'] as String;
    final where = 'state $state, event "$event", transition "$id"';
    _requireKeys(file, where, jsonTransition, _transitionKeys);
    _requireValue(file, where, 'id', transition.id, id);
    _requireValue(file, where, 'from', transition.from, jsonTransition['from']);
    _requireValue(
      file,
      where,
      'on',
      transition.on.canonical,
      event,
    );
    _requireValue(
      file,
      where,
      'guard',
      _guardExpression(transition.guard),
      jsonTransition['guard'],
    );
    _checkActions(
      file,
      where,
      transition.actions,
      jsonTransition['actions'] as List<dynamic>,
    );
    _requireValue(file, where, 'next', transition.next, jsonTransition['next']);
    _requireValue(
      file,
      where,
      'notes',
      transition.notes,
      jsonTransition['notes'],
    );
    _checkReferences(
      file,
      where,
      transition.references,
      jsonTransition['references'] as List<dynamic>,
    );
    _checkLoops(
      file,
      where,
      transition.loops,
      jsonTransition['loops'] as List<dynamic>,
    );
  }

  final jsonSaves =
      ((json['saves'] as List<dynamic>?) ?? const <dynamic>[]).cast<String>();
  if (page.saves.length != jsonSaves.length) {
    fail('$file: $pageWhere: save count mismatch: Dart table has '
        '${page.saves.length}, JSON has ${jsonSaves.length}');
  }
  for (var i = 0; i < jsonSaves.length; i++) {
    _requireValue(
      file,
      pageWhere,
      'saves[$i]',
      page.saves[i].canonical,
      jsonSaves[i],
    );
  }
}

void _checkSubroutinesPage(
  String file,
  Map<String, dynamic> json,
  SubroutinesPage page,
) {
  final pageWhere = 'machine ${json['machine']}';
  _requireKeys(file, pageWhere, json, _subroutinesPageKeys);
  _requireValue(file, pageWhere, 'machine', page.machine, json['machine']);
  _checkSource(
    file,
    pageWhere,
    page.source,
    json['source'] as Map<String, dynamic>,
  );

  final jsonSubroutines =
      (json['subroutines'] as List<dynamic>).cast<Map<String, dynamic>>();
  if (page.subroutines.length != jsonSubroutines.length) {
    fail('$file: $pageWhere: subroutine count mismatch: Dart table has '
        '${page.subroutines.length}, JSON has ${jsonSubroutines.length}');
  }
  for (var i = 0; i < jsonSubroutines.length; i++) {
    final jsonSubroutine = jsonSubroutines[i];
    final subroutine = page.subroutines[i];
    final name = jsonSubroutine['name'] as String;
    final where = '$pageWhere, subroutine "$name"';
    _requireKeys(file, where, jsonSubroutine, _subroutineSpecKeys);
    _requireValue(file, where, 'name', subroutine.name, name);
    _requireValue(
      file,
      where,
      'notes',
      subroutine.notes,
      jsonSubroutine['notes'],
    );
    _checkReferences(
      file,
      where,
      subroutine.references,
      jsonSubroutine['references'] as List<dynamic>,
    );

    final jsonPaths =
        (jsonSubroutine['paths'] as List<dynamic>).cast<Map<String, dynamic>>();
    if (subroutine.paths.length != jsonPaths.length) {
      fail('$file: $where: path count mismatch: Dart table has '
          '${subroutine.paths.length}, JSON has ${jsonPaths.length}');
    }
    for (var j = 0; j < jsonPaths.length; j++) {
      final jsonPath = jsonPaths[j];
      final path = subroutine.paths[j];
      final pathId = jsonPath['id'] as String;
      final pathWhere = '$where, path "$pathId"';
      _requireKeys(file, pathWhere, jsonPath, _subroutinePathKeys);
      _requireValue(file, pathWhere, 'id', path.id, pathId);
      _requireValue(
        file,
        pathWhere,
        'guard',
        _guardExpression(path.guard),
        jsonPath['guard'],
      );
      _checkActions(
        file,
        pathWhere,
        path.actions,
        jsonPath['actions'] as List<dynamic>,
      );
      _requireValue(file, pathWhere, 'notes', path.notes, jsonPath['notes']);
      _checkReferences(
        file,
        pathWhere,
        path.references,
        jsonPath['references'] as List<dynamic>,
      );
      _checkLoops(
        file,
        pathWhere,
        path.loops,
        jsonPath['loops'] as List<dynamic>,
      );
    }
  }
}
