import { stripTypeScriptTypes } from 'node:module';
import { parse } from '../vendor/acorn.mjs';
import { traceFor } from './preview.mjs';

const observations = new Set([
  'getCapabilities', 'listApps', 'findApps', 'getState', 'getWindows', 'getWindow',
  'getAccessibilityTree', 'listActions', 'getActionSchema', 'getScreenshot',
]);
const collection = new Set([
  'slice', 'includes', 'startsWith', 'endsWith', 'toLowerCase', 'find', 'filter', 'map',
  'split', 'join', 'trim', 'indexOf',
]);
const methods = new Set([
  ...observations, 'getApp', 'launch', 'activate', 'show',
  'invoke', 'performAction', 'setValue', 'selectText',
  'mouseMove', 'click', 'scroll', 'drag', 'typeText', 'paste', 'pressKey',
  ...collection,
]);
const unsafeKey = new Set(['__proto__','constructor','prototype']);
const fields = new Set([
  'diagnostics', 'enumTotal', 'eligibleCount', 'openDenied', 'processNameFallback', 'aumidFallback', 'resolvedCount', 'internalExcluded', 'jobUiRestrictions',
  'id', 'windowId', 'appHandle', 'displayName', 'name', 'title', 'appName', 'identity', 'isRunning', 'pid',
  'windows', 'apps', 'bounds', 'x', 'y', 'width', 'height', 'isOnScreen', 'onCurrentSpace', 'length',
  'permissions', 'sessionLocked', 'platform', 'methods', 'systemInput', 'screenRecording', 'accessibility',
  'dispatched', 'foregroundChanged', 'hoverRoute', 'systemPointerMoved',
]);
const protectedNames = new Set([
  ...Object.getOwnPropertyNames(globalThis), 'cua', 'inspect', 'tools', 'arguments',
  'global', 'require', 'module', 'exports',
]);
const identifier = /^[a-zA-Z][a-zA-Z0-9_]{0,63}$/;
const options = new Set([
  'includeMenus', 'details', 'showDiff', 'maxElements', 'maxDepth', 'relative', 'mouseButton',
  'clickCount', 'modifiers', 'holdMs', 'useSystemInput', 'x', 'y', 'deltaLinesX', 'deltaLinesY',
  'prefix', 'suffix', 'selectionType', 'format', 'width', 'height', 'orientation', 'count',
]);

const unsupported = what => { throw new Error(`Unsupported CUA program syntax: ${what}`); };
const local = name => identifier.test(name) && !protectedNames.has(name);
const numberOperators = new Set(['+', '-', '*', '/', '%', '===', '!==', '==', '!=', '<', '<=', '>', '>=']);

export function validateProgram(args, retained = new Set()) {
  if (!args || Array.isArray(args) || typeof args !== 'object'
    || Object.keys(args).some(key => !['code', 'description', 'timeoutMs'].includes(key))
    || typeof args.code !== 'string' || !args.code.trim() || args.code.length > 3500
    || typeof args.description !== 'string' || !args.description.trim() || args.description.length > 200
    || (args.timeoutMs !== undefined && (!Number.isInteger(args.timeoutMs)
      || args.timeoutMs < 1 || args.timeoutMs > 120000))) {
    throw new Error('Use code (1–3500 characters), description (1–200 characters) and optionally timeoutMs (1–120000).');
  }

  let tree;
  let code;
  try {
    code = stripTypeScriptTypes(args.code);
    tree = parse(code, { ecmaVersion: 'latest', sourceType: 'module' });
  } catch (error) {
    unsupported(error.message);
  }
  let nodes = 0;
  let calls = 0;
  let screenshots = 0;
  let writes = 0;
  let splitCalls = 0;
  let joinCalls = 0;
  const observed = [];
  const variables = new Set(retained);
  const declared = [];
  const stringLiteral = (node, minLen, maxLen) =>
    node?.type === 'Literal' && typeof node.value === 'string' && !node.regex
    && node.value.length >= minLen && node.value.length <= maxLen;
  const intLiteral = (node, min, max) =>
    node?.type === 'Literal' && Number.isInteger(node.value) && node.value >= min && node.value <= max;

  function expression(node, callback, output = false) {
    if (++nodes > 240) unsupported('expression limit exceeded');
    switch (node.type) {
      case 'Literal':
        if (node.regex || node.bigint) unsupported('regex and bigint literals');
        return;
      case 'Identifier':
        if (!variables.has(node.name) && node.name !== callback && node.name !== 'undefined') unsupported(node.name);
        return;
      case 'MemberExpression':
        if (node.optional || (node.computed
          ? node.property.type !== 'Literal' || !Number.isInteger(node.property.value) || node.property.value < 0
          : !fields.has(node.property.name))) unsupported('property access');
        expression(node.object, callback);
        return;
      case 'AwaitExpression':
        if (callback) unsupported('await in collection callback');
        expression(node.argument, callback);
        return;
      case 'CallExpression': {
        if (node.optional || ++calls > 22) unsupported('call limit or optional call');
        const { callee } = node;
        let method;
        if (!callback && callee.type === 'Identifier' && callee.name === 'inspect') {
          method = 'inspect';
        } else if (callee.type === 'MemberExpression' && !callee.computed && !callee.optional
          && methods.has(callee.property.name)) {
          method = callee.property.name;
          if (callback && !collection.has(method)) unsupported('CUA call in collection callback');
          if (!(callee.object.type === 'Identifier' && callee.object.name === 'cua')) {
            expression(callee.object, callback);
          }
        } else unsupported('call target');
        if (method === 'trim' && node.arguments.length !== 0) {
          unsupported('trim takes no arguments');
        }
        if (method === 'split') {
          if (callback || ++splitCalls > 4
            || node.arguments.length !== 2
            || !stringLiteral(node.arguments[0], 1, 4)
            || !intLiteral(node.arguments[1], 1, 2000)) {
            unsupported('split is disallowed in callbacks and requires a short non-empty string literal (1..4 chars) and explicit integer limit (1..2000), max 4 calls');
          }
        }
        if (method === 'join') {
          if (callback || ++joinCalls > 4
            || node.arguments.length > 1
            || (node.arguments.length === 1 && !stringLiteral(node.arguments[0], 0, 4))) {
            unsupported('join is disallowed in callbacks and takes at most one short string literal separator (0..4 chars), max 4 calls');
          }
        }
        if (method === 'indexOf') {
          if (node.arguments.length < 1 || node.arguments.length > 2
            || !stringLiteral(node.arguments[0], 1, 64)
            || (node.arguments.length === 2 && !intLiteral(node.arguments[1], 0, 100000))) {
            unsupported('indexOf requires a short string literal and optional non-negative integer offset');
          }
        }
        if (method === 'getScreenshot' && ++screenshots > 2) unsupported('at most two screenshots per program');
        if (!observations.has(method) && !collection.has(method) && method !== 'inspect') writes++;
        if (!collection.has(method) && method !== 'inspect') observed.push(method);
        for (const argument of node.arguments) {
          if (['find', 'filter', 'map'].includes(method) && argument.type === 'ArrowFunctionExpression') {
            if (callback || argument.async || !argument.expression || argument.params.length !== 1
              || argument.params[0].type !== 'Identifier' || !local(argument.params[0].name)) {
              unsupported('collection callback must be a simple one-parameter expression');
            }
            expression(argument.body, argument.params[0].name, output && method === 'map');
          } else expression(argument, callback, method === 'inspect');
        }
        return;
      }
      case 'ArrayExpression':
        if (node.elements.length > 40 || node.elements.some(element => element === null)) unsupported('array literal');
        for (const element of node.elements) expression(element, callback, output);
        return;
      case 'ObjectExpression':
        for (const item of node.properties) {
          if (item.type !== 'Property' || item.computed || item.method || item.kind !== 'init')
            unsupported('object property');
          const key = item.key.name ?? item.key.value;
          if (output) {
            if ((typeof key !== 'string' && typeof key !== 'number') || unsafeKey.has(key))
              unsupported('output key');
          } else if (item.shorthand || !options.has(key)) unsupported('option name');
          expression(item.value, callback, output);
        }
        return;
      case 'UnaryExpression':
        if (!['-', '+', '!'].includes(node.operator)) unsupported(node.operator);
        expression(node.argument, callback);
        return;
      case 'BinaryExpression':
      case 'LogicalExpression':
        if (!numberOperators.has(node.operator) && !['&&', '||', '??'].includes(node.operator)) unsupported(node.operator);
        expression(node.left, callback);
        expression(node.right, callback);
        return;
      case 'ConditionalExpression':
        expression(node.test, callback);
        expression(node.consequent, callback, output);
        expression(node.alternate, callback, output);
        return;
      case 'AssignmentExpression':
        if (callback || node.operator !== '=' || node.left.type !== 'Identifier' || !variables.has(node.left.name)) {
          unsupported('assignment other than to a retained local');
        }
        expression(node.right, callback);
        return;
      default:
        unsupported(node.type);
    }
  }
  if (tree.body.length > 18) unsupported('statement limit exceeded');
  for (const statement of tree.body) {
    if (statement.type === 'EmptyStatement') continue;
    if (statement.type === 'ExpressionStatement') {
      expression(statement.expression);
    } else if (statement.type === 'VariableDeclaration') {
      for (const declaration of statement.declarations) {
        if (declaration.id.type !== 'Identifier' || !local(declaration.id.name)) unsupported('variable declaration');
        if (declaration.init) expression(declaration.init);
        variables.add(declaration.id.name);
        declared.push(declaration.id.name);
      }
    } else unsupported(statement.type);
  }
  // Send exactly the executable statements the parser accepted. Type annotations are erased.
  return { code, writes, observed, declared, trace: traceFor(tree) };
}
